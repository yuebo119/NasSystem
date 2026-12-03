namespace NasSystem.Api.Hubs;

using Microsoft.AspNetCore.SignalR;
using NasSystem.Domain.Events;
using NasSystem.Domain.Services;

/// <summary>用户安全状态变化时立即通知该用户的在线连接退出。</summary>
public sealed class UserSessionRevokedHandler(
    IHubContext<NasHub> hubContext,
    Microsoft.Extensions.Logging.ILogger<UserSessionRevokedHandler> logger) : IDomainEventHandler<UserSessionRevokedEvent>
{
    public async Task HandleAsync(UserSessionRevokedEvent domainEvent, CancellationToken cancellationToken = default)
    {
        logger.LogInformation("会话撤销推送: UserId={UserId}", domainEvent.UserId);
        await hubContext.Clients.User(domainEvent.UserId.ToString())
            .SendAsync("SessionRevoked", cancellationToken);
    }
}
