// =============================================================================
// NasSystem.Domain - User.cs
// 用户实体
// =============================================================================

namespace NasSystem.Domain.Entities;

using NasSystem.Domain.Common;
using NasSystem.Domain.Enums;
using NasSystem.Domain.Events;

/// <summary>
/// 用户实体
/// </summary>
public sealed class User : Entity
{
    /// <summary>
    /// 用户名 (唯一)
    /// </summary>
    public string Username { get; private set; } = string.Empty;

    /// <summary>
    /// 密码哈希
    /// </summary>
    public string PasswordHash { get; private set; } = string.Empty;

    /// <summary>
    /// 密码盐值
    /// </summary>
    public string PasswordSalt { get; private set; } = string.Empty;

    /// <summary>
    /// 显示名称
    /// </summary>
    public string? DisplayName { get; private set; }

    /// <summary>
    /// 邮箱地址
    /// </summary>
    public string? Email { get; private set; }

    /// <summary>
    /// 用户角色
    /// </summary>
    public UserRole Role { get; private set; } = UserRole.User;

    /// <summary>
    /// 是否启用
    /// </summary>
    public bool IsEnabled { get; private set; } = true;

    /// <summary>
    /// 最后登录时间
    /// </summary>
    public DateTime? LastLoginAt { get; private set; }

    /// <summary>
    /// 用户配额 (字节)，null 表示无限制
    /// </summary>
    public long? QuotaBytes { get; private set; }

    /// <summary>
    /// 已使用空间 (字节)
    /// </summary>
    public long UsedBytes { get; private set; }

    /// <summary>
    /// 用户主目录路径
    /// </summary>
    public string HomeDirectory { get; private set; } = string.Empty;

    /// <summary>会话版本：改密、改角色或禁用时递增，使已签发令牌立即失效。</summary>
    public int TokenVersion { get; private set; }

    /// <summary>
    /// 创建新用户
    /// </summary>
    public static User Create(
        string username,
        string passwordHash,
        string passwordSalt,
        UserRole role = UserRole.User,
        string? displayName = null,
        string? email = null)
    {
        // ITM-N20：用户名与凭据字段是身份不变量的根，工厂入口强制非空
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordSalt);

        var user = new User
        {
            Username = username.ToLowerInvariant(),
            PasswordHash = passwordHash,
            PasswordSalt = passwordSalt,
            Role = role,
            DisplayName = displayName ?? username,
            Email = email,
            HomeDirectory = $"/home/{username.ToLowerInvariant()}"
        };

        user.AddDomainEvent(new UserCreatedEvent(user.Id, user.Username));
        return user;
    }

    /// <summary>
    /// 更新密码
    /// </summary>
    public void UpdatePassword(string newPasswordHash, string newPasswordSalt)
    {
        PasswordHash = newPasswordHash;
        PasswordSalt = newPasswordSalt;
        TokenVersion++;
        MarkAsModified();
        AddDomainEvent(new UserPasswordChangedEvent(Id));
        AddDomainEvent(new UserSessionRevokedEvent(Id));
    }

    /// <summary>
    /// 更新个人信息
    /// </summary>
    public void UpdateProfile(string? displayName, string? email)
    {
        DisplayName = displayName;
        Email = email;
        MarkAsModified();
    }

    /// <summary>
    /// 更新角色
    /// </summary>
    public void UpdateRole(UserRole newRole)
    {
        var oldRole = Role;
        Role = newRole;
        TokenVersion++;
        MarkAsModified();
        AddDomainEvent(new UserRoleChangedEvent(Id, oldRole, newRole));
        AddDomainEvent(new UserSessionRevokedEvent(Id));
    }

    /// <summary>
    /// 启用/禁用用户
    /// </summary>
    public void SetEnabled(bool enabled)
    {
        IsEnabled = enabled;
        TokenVersion++;
        MarkAsModified();
        AddDomainEvent(new UserSessionRevokedEvent(Id));
    }

    /// <summary>
    /// 记录登录
    /// </summary>
    public void RecordLogin()
    {
        LastLoginAt = DateTime.UtcNow;
        MarkAsModified();
    }

    /// <summary>
    /// 设置配额
    /// </summary>
    public void SetQuota(long? quotaBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(quotaBytes ?? 0);
        QuotaBytes = quotaBytes;
        MarkAsModified();
    }

    /// <summary>
    /// 更新已使用空间
    /// </summary>
    public void UpdateUsedSpace(long usedBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(usedBytes);
        UsedBytes = usedBytes;
        MarkAsModified();
    }

    /// <summary>
    /// 检查是否超出配额
    /// </summary>
    public bool IsOverQuota => QuotaBytes.HasValue && UsedBytes > QuotaBytes.Value;

    /// <summary>
    /// 获取剩余配额
    /// </summary>
    public long? RemainingQuota => QuotaBytes.HasValue ? QuotaBytes.Value - UsedBytes : null;

    /// <summary>
    /// 从持久化状态恢复实体（供基础设施层影子模型映射使用）。动因见 <see cref="FileItem.Restore"/>。
    /// </summary>
    internal static User Restore(
        Guid id,
        string username,
        string passwordHash,
        string passwordSalt,
        string? displayName,
        string? email,
        UserRole role,
        bool isEnabled,
        DateTime? lastLoginAt,
        long? quotaBytes,
        long usedBytes,
        string homeDirectory,
        int tokenVersion,
        DateTime createdAt,
        DateTime? updatedAt)
    {
        return new User
        {
            Id = id,
            Username = username,
            PasswordHash = passwordHash,
            PasswordSalt = passwordSalt,
            DisplayName = displayName,
            Email = email,
            Role = role,
            IsEnabled = isEnabled,
            LastLoginAt = lastLoginAt,
            QuotaBytes = quotaBytes,
            UsedBytes = usedBytes,
            HomeDirectory = homeDirectory,
            TokenVersion = tokenVersion,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt,
        };
    }
}
