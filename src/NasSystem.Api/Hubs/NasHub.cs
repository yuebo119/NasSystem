// =============================================================================
// NasSystem.Api - NasHub.cs
// SignalR 实时通信 Hub
// =============================================================================

namespace NasSystem.Api.Hubs;

using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;
using NasSystem.Application.Notifications;
using NasSystem.Domain.Repositories;
using NasSystem.Infrastructure.Services;

/// <summary>
/// NAS 系统实时通信 Hub
/// </summary>
public sealed class NasHub : Hub
{
    private readonly TimeSpan _sessionValidationInterval;
    private readonly ILogger<NasHub> _logger;
    private readonly IUserRepository _users;

    public NasHub(ILogger<NasHub> logger, IUserRepository users, TimeSpan? sessionValidationInterval = null)
    {
        _logger = logger;
        _users = users;
        _sessionValidationInterval = sessionValidationInterval ?? TimeSpan.FromSeconds(5);
    }

    public override async Task OnConnectedAsync()
    {
        _logger.LogDebug("客户端连接: {ConnectionId}, UserIdentifier={UserIdentifier}",
            Context.ConnectionId, Context.UserIdentifier);
        await base.OnConnectedAsync();

        var idClaim = Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var versionClaim = Context.User?.FindFirst(JwtService.TokenVersionClaim)?.Value;
        if (!Guid.TryParse(idClaim, out var userId) || !int.TryParse(versionClaim, out var tokenVersion))
        {
            Context.Abort();
            return;
        }
        _ = ValidateSessionLoopAsync(userId, tokenVersion);
    }

    internal async Task ValidateSessionLoopAsync(Guid userId, int tokenVersion)
    {
        while (!Context.ConnectionAborted.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_sessionValidationInterval, Context.ConnectionAborted);
                var user = await _users.GetByIdAsync(userId, Context.ConnectionAborted);
                if (user is null || !user.IsEnabled || user.TokenVersion != tokenVersion)
                {
                    _logger.LogInformation("会话已撤销，断开 SignalR 连接: {ConnectionId}", Context.ConnectionId);
                    try
                    {
                        await Clients.User(userId.ToString()).SendAsync("SessionRevoked", Context.ConnectionAborted);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "会话撤销推送失败，仍断开连接: {ConnectionId}", Context.ConnectionId);
                    }
                    Context.Abort();
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                // 瞬时数据库故障不断开；下一轮继续校验，撤销最迟在故障恢复后生效
                _logger.LogWarning(ex, "SignalR 会话校验失败: {ConnectionId}", Context.ConnectionId);
            }
        }
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        _logger.LogInformation("客户端断开: {ConnectionId}", Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    private string UserGroupPrefix
    {
        get
        {
            var userId = Context.UserIdentifier;
            if (string.IsNullOrEmpty(userId))
                throw new HubException("连接缺少用户标识");
            return $"user:{userId}:";
        }
    }

    internal static string NormalizeGroupPath(string path)
    {
        var normalized = string.IsNullOrWhiteSpace(path) ? "/" : path.Replace('\\', '/');
        if (!normalized.StartsWith('/'))
            normalized = "/" + normalized;
        return normalized.Length > 1 ? normalized.TrimEnd('/') : normalized;
    }

    /// <summary>
    /// 订阅文件变更通知。组名带用户前缀，虚拟路径相同的不同用户不会互收事件。
    /// </summary>
    public async Task SubscribeToPath(string path)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"{UserGroupPrefix}path:{NormalizeGroupPath(path)}");
        _logger.LogDebug("客户端 {ConnectionId} 订阅路径: {Path}", Context.ConnectionId, path);
    }

    /// <summary>
    /// 取消订阅文件变更通知
    /// </summary>
    public async Task UnsubscribeFromPath(string path)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"{UserGroupPrefix}path:{NormalizeGroupPath(path)}");
        _logger.LogDebug("客户端 {ConnectionId} 取消订阅路径: {Path}", Context.ConnectionId, path);
    }

    /// <summary>
    /// 订阅全局文件变更（聚合视图用）
    /// </summary>
    /// <remarks>
    /// 目录组（SubscribeToPath）的语义是"我正浏览这个目录"；Dashboard 这类
    /// 聚合视图（统计/最近文件/回收站）没有当前目录概念，任何目录的写操作
    /// 都与它相关，只订目录组收不到深层目录的变更。全局组补这个缺口。
    /// 同一连接同时在两个组里会收到重复事件，消费端都是幂等刷新，无副作用
    /// </remarks>
    public async Task SubscribeToAll()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"{UserGroupPrefix}all");
        _logger.LogDebug("客户端 {ConnectionId} 订阅全局文件变更", Context.ConnectionId);
    }

    /// <summary>
    /// 取消订阅全局文件变更
    /// </summary>
    public async Task UnsubscribeFromAll()
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"{UserGroupPrefix}all");
        _logger.LogDebug("客户端 {ConnectionId} 取消订阅全局文件变更", Context.ConnectionId);
    }
}


/// <summary>
/// Hub 通知服务实现。
/// </summary>
/// <remarks>
/// 【分层论证】为什么实现放在 Api 层而接口在 Application/Notifications：
/// 推送的技术载体（IHubContext/SignalR）是表现层基础设施，Domain/Application 不应感知；
/// Application 服务仅依赖抽象接口在用例成功路径发出事件，实现经 DI 注入。
/// 这与 ILogger/MailKit 等横切关注点的"接口在内、实现在外"布局一致。
/// </remarks>
public sealed class HubNotificationService(
    IHubContext<NasHub> hubContext,
    NasSystem.Domain.Services.IDateTimeProvider dateTime) : IHubNotificationService
{
    /// <summary>
    /// 向订阅了 <paramref name="path"/> 的客户端推送变更。
    /// </summary>
    /// <remarks>
    /// <b>参数 path 就是订阅组名本身，不再取它的父目录</b>。调用方
    /// （FileService.NotifyChangedAsync）传进来的已经是受影响的父目录，
    /// 这里再取一次 GetDirectoryName 会得到祖父目录：在 /docs 里建文件夹时
    /// 组名算成 path:/，而浏览 /docs 的客户端订阅的是 path:/docs，永远收不到。
    /// 该缺陷让"实时刷新闭环"只在根目录生效，其余目录全靠 mutation 后前端
    /// 主动 reload 兜底。根目录文件不受影响是因为 GetDirectoryName("/") 返回 null，
    /// 被归一回 "/"，恰好等于原值。
    /// </remarks>
    public async Task NotifyFileChangedAsync(Guid userId, string path, FileChangeType changeType, object? data = null)
    {
        var groupPath = NasHub.NormalizeGroupPath(path);
        var userPrefix = $"user:{userId}:";

        var payload = new
        {
            Path = path,
            ChangeType = changeType.ToString(),
            Data = data,
            Timestamp = dateTime.UtcNow
        };

        // 目录组：浏览该目录的客户端（Files 页等）做精准静默刷新
        await hubContext.Clients.Group($"{userPrefix}path:{groupPath}").SendAsync("FileChanged", payload);

        // 全局组：Dashboard 等聚合视图订阅。对目录组订阅者是冗余推送，
        // 但消费端都是幂等刷新（防抖后重拉聚合数据），重复无副作用
        await hubContext.Clients.Group($"{userPrefix}all").SendAsync("FileChanged", payload);
    }
}
