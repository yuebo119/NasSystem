// =============================================================================
// NasSystem.Infrastructure - Persistence/UserRow.cs
// Users 表的行模型（影子模型）
// =============================================================================

using NasSystem.Domain.Enums;
using PalORM;

namespace NasSystem.Infrastructure.Persistence;

/// <summary>Users 表的行模型。设计动因见 <see cref="FileItemRow"/> 的remarks。</summary>
[Table("Users")]
[Index("IX_Users_IsEnabled", nameof(IsEnabled))]
[Index("IX_Users_Username", nameof(Username), Unique = true)]
public partial class UserRow
{
    [Key(AutoIncrement = false)]
    [Column("Id")]
    public Guid Id { get; set; }

    [Column("Username")] public string Username { get; set; } = string.Empty;
    [Column("PasswordHash")] public string PasswordHash { get; set; } = string.Empty;
    [Column("PasswordSalt")] public string PasswordSalt { get; set; } = string.Empty;
    [Column("DisplayName")] public string? DisplayName { get; set; }
    [Column("Email")] public string? Email { get; set; }
    [Column("Role", StoreAs = StoreAs.AsInt32)]
    public UserRole Role { get; set; }
    [Column("IsEnabled")] public bool IsEnabled { get; set; }
    [Column("LastLoginAt")] public DateTime? LastLoginAt { get; set; }
    [Column("QuotaBytes")] public long? QuotaBytes { get; set; }
    [Column("UsedBytes")] public long UsedBytes { get; set; }
    [Column("HomeDirectory")] public string HomeDirectory { get; set; } = string.Empty;
    [Column("TokenVersion")] public int TokenVersion { get; set; }
    [Column("CreatedAt")] public DateTime CreatedAt { get; set; }
    [Column("UpdatedAt")] public DateTime? UpdatedAt { get; set; }
}
