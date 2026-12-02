// =============================================================================
// NasSystem.Infrastructure - Persistence/RowMapper.cs
// 行模型与领域实体的双向映射
// =============================================================================

namespace NasSystem.Infrastructure.Persistence;

using NasSystem.Domain.Entities;

/// <summary>
/// 影子行模型与领域实体的双向转换。
/// </summary>
/// <remarks>
/// 枚举在库里是 INTEGER，此处集中做 int 与枚举的换算，仓储不重复处理。
/// 时间一律原样传递：SQLite 存 TEXT，EF 与 PalORM 读出来都是 Kind=Unspecified
/// （已实测对照），不做时区假设。
/// </remarks>
public static class RowMapper
{
    public static FileItem ToDomain(this FileItemRow row) =>
        FileItem.Restore(
            row.Id, row.Name, row.Path, row.PhysicalPath, row.ItemType,
            row.SizeBytes, row.MimeType, row.Extension, row.Hash,
            row.StoragePoolId, row.OwnerId, row.ParentId,
            row.IsDeleted, row.DeletedAt, row.IsHidden, row.IsSystem, row.IsReadOnly,
            row.CreatedAt, row.UpdatedAt);

    public static FileItemRow ToRow(this FileItem entity) =>
        new()
        {
            Id = entity.Id,
            Name = entity.Name,
            Path = entity.Path,
            PhysicalPath = entity.PhysicalPath,
            ItemType = entity.ItemType,
            SizeBytes = entity.SizeBytes,
            MimeType = entity.MimeType,
            Extension = entity.Extension,
            Hash = entity.Hash,
            StoragePoolId = entity.StoragePoolId,
            OwnerId = entity.OwnerId,
            ParentId = entity.ParentId,
            IsDeleted = entity.IsDeleted,
            DeletedAt = entity.DeletedAt,
            IsHidden = entity.IsHidden,
            IsSystem = entity.IsSystem,
            IsReadOnly = entity.IsReadOnly,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt,
        };

    public static User ToDomain(this UserRow row) =>
        User.Restore(
            row.Id, row.Username, row.PasswordHash, row.PasswordSalt,
            row.DisplayName, row.Email, row.Role,
            row.IsEnabled, row.LastLoginAt, row.QuotaBytes, row.UsedBytes,
            row.HomeDirectory, row.TokenVersion, row.CreatedAt, row.UpdatedAt);

    public static UserRow ToRow(this User entity) =>
        new()
        {
            Id = entity.Id,
            Username = entity.Username,
            PasswordHash = entity.PasswordHash,
            PasswordSalt = entity.PasswordSalt,
            DisplayName = entity.DisplayName,
            Email = entity.Email,
            Role = entity.Role,
            IsEnabled = entity.IsEnabled,
            LastLoginAt = entity.LastLoginAt,
            QuotaBytes = entity.QuotaBytes,
            UsedBytes = entity.UsedBytes,
            HomeDirectory = entity.HomeDirectory,
            TokenVersion = entity.TokenVersion,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt,
        };

    public static StoragePool ToDomain(this StoragePoolRow row) =>
        StoragePool.Restore(
            row.Id, row.Name, row.MountPath, row.Description,
            row.IsDefault, row.IsEnabled, row.FolderSizeBytes, row.UsedBytes,
            row.MaxCapacityBytes, row.CreatedAt, row.UpdatedAt);

    public static StoragePoolRow ToRow(this StoragePool entity) =>
        new()
        {
            Id = entity.Id,
            Name = entity.Name,
            MountPath = entity.MountPath,
            Description = entity.Description,
            IsDefault = entity.IsDefault,
            IsEnabled = entity.IsEnabled,
            FolderSizeBytes = entity.FolderSizeBytes,
            UsedBytes = entity.UsedBytes,
            MaxCapacityBytes = entity.MaxCapacityBytes,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt,
        };

    public static FileShare ToDomain(this FileShareRow row, FileItem? fileItem = null, User? createdByUser = null) =>
        FileShare.Restore(
            row.Id, row.ShareCode, row.FileItemId, row.AccessType,
            row.PasswordHash, row.Permission,
            row.ExpiresAt, row.MaxDownloads, row.DownloadCount,
            row.CreatedByUserId, row.IsEnabled, row.CreatedAt, row.UpdatedAt,
            fileItem, createdByUser);

    public static FileShareRow ToRow(this FileShare entity) =>
        new()
        {
            Id = entity.Id,
            ShareCode = entity.ShareCode,
            FileItemId = entity.FileItemId,
            AccessType = entity.AccessType,
            PasswordHash = entity.PasswordHash,
            Permission = entity.Permission,
            ExpiresAt = entity.ExpiresAt,
            MaxDownloads = entity.MaxDownloads,
            DownloadCount = entity.DownloadCount,
            CreatedByUserId = entity.CreatedByUserId,
            IsEnabled = entity.IsEnabled,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt,
        };

    public static FileVersion ToDomain(this FileVersionRow row, FileItem? fileItem = null, User? createdByUser = null) =>
        FileVersion.Restore(
            row.Id, row.FileItemId, row.VersionNumber, row.StoragePath,
            row.FileSize, row.FileHash, row.Comment,
            row.IsCurrent, row.CreatedByUserId, row.CreatedAt, row.UpdatedAt,
            fileItem, createdByUser);

    public static FileVersionRow ToRow(this FileVersion entity) =>
        new()
        {
            Id = entity.Id,
            FileItemId = entity.FileItemId,
            VersionNumber = entity.VersionNumber,
            StoragePath = entity.StoragePath,
            FileSize = entity.FileSize,
            FileHash = entity.FileHash,
            Comment = entity.Comment,
            IsCurrent = entity.IsCurrent,
            CreatedByUserId = entity.CreatedByUserId,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt,
        };

    public static BackupDevice ToDomain(this BackupDeviceRow row) =>
        BackupDevice.Restore(
            row.Id, row.UserId, row.Name, row.DeviceModel,
            row.LastSyncAt, row.LastSyncFileCount, row.IsRevoked,
            row.CreatedAt, row.UpdatedAt);

    public static BackupDeviceRow ToRow(this BackupDevice entity) =>
        new()
        {
            Id = entity.Id,
            UserId = entity.UserId,
            Name = entity.Name,
            DeviceModel = entity.DeviceModel,
            LastSyncAt = entity.LastSyncAt,
            LastSyncFileCount = entity.LastSyncFileCount,
            IsRevoked = entity.IsRevoked,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt,
        };

    public static FileOcrText ToDomain(this FileOcrTextRow row) =>
        FileOcrText.Restore(
            row.Id, row.FileItemId, row.Text, row.CharCount,
            row.Model, row.ElapsedMs, row.CreatedAt, ParseOcrRegions(row.Regions));

    /// <summary>
    /// 区域 JSON 列 → 强类型列表。Domain 只接收解析后的列表，不感知存储格式。
    /// null/空/损坏/坐标数不为 8 一律降级为空列表或过滤该行：位置信息是增强，
    /// 不能影响文本主流程（原实现在 Domain 实体的 ParseMany，2026-10-22 第 3 轮移到映射层）。
    /// </summary>
    internal static IReadOnlyList<OcrTextRegion> ParseOcrRegions(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];

        try
        {
            var rows = System.Text.Json.JsonSerializer.Deserialize<List<OcrTextRegion>>(json);
            return rows?
                .Where(r => !string.IsNullOrEmpty(r.Text) && r.Points is { Length: 8 })
                .Select(r => new OcrTextRegion(r.Text, r.Points!))
                .ToList() ?? [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    public static FileOcrTextRow ToRow(this FileOcrText entity) =>
        new()
        {
            Id = entity.Id,
            FileItemId = entity.FileItemId,
            Text = entity.Text,
            // 区域坐标存 JSON 文本列（2026-10-21 OCR 叠加定位）。空列表存 null
            // 而非 "[]"：null 与存量行同形，读取侧一律按"无位置信息"降级
            Regions = entity.Regions.Count > 0
                ? System.Text.Json.JsonSerializer.Serialize(entity.Regions)
                : null,
            CharCount = entity.CharCount,
            Model = entity.Model,
            ElapsedMs = entity.ElapsedMs,
            CreatedAt = entity.CreatedAt,
        };

    public static SystemSetting ToDomain(this SystemSettingRow row) =>
        SystemSetting.Restore(row.Id, row.Key, row.Value, row.UpdatedAt);

    public static SystemSettingRow ToRow(this SystemSetting entity) =>
        new()
        {
            Id = entity.Id,
            Key = entity.Key,
            Value = entity.Value,
            UpdatedAt = entity.UpdatedAt,
        };

    public static DirectorySnapshot ToDomain(this DirectorySnapshotRow row) =>
        DirectorySnapshot.Restore(
            row.Id, row.Name, row.RootPath, (NasSystem.Domain.Enums.SnapshotStatus)row.Status,
            row.FileCount, row.FolderCount, row.TotalSizeBytes,
            row.CreatedByUserId, row.Error, row.CreatedAt, row.UpdatedAt);

    public static DirectorySnapshotRow ToRow(this DirectorySnapshot entity) =>
        new()
        {
            Id = entity.Id,
            Name = entity.Name,
            RootPath = entity.RootPath,
            Status = (int)entity.Status,
            FileCount = entity.FileCount,
            FolderCount = entity.FolderCount,
            TotalSizeBytes = entity.TotalSizeBytes,
            CreatedByUserId = entity.CreatedByUserId,
            Error = entity.Error,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt,
        };

    public static SnapshotEntry ToDomain(this SnapshotEntryRow row) =>
        SnapshotEntry.Restore(
            row.Id, row.SnapshotId, row.RelativePath,
            row.IsFolder, row.SizeBytes, row.ContentHash, row.LastModified);

    public static SnapshotEntryRow ToRow(this SnapshotEntry entity) =>
        new()
        {
            Id = entity.Id,
            SnapshotId = entity.SnapshotId,
            RelativePath = entity.RelativePath,
            IsFolder = entity.IsFolder,
            SizeBytes = entity.SizeBytes,
            ContentHash = entity.ContentHash,
            LastModified = entity.LastModified,
        };

    public static ProtectedDirectory ToDomain(this ProtectedDirectoryRow row) =>
        ProtectedDirectory.Restore(
            row.Id, row.FileItemId, row.MarkedByUserId, row.Note,
            row.CreatedAt, row.UpdatedAt);

    public static ProtectedDirectoryRow ToRow(this ProtectedDirectory entity) =>
        new()
        {
            Id = entity.Id,
            FileItemId = entity.FileItemId,
            MarkedByUserId = entity.MarkedByUserId,
            Note = entity.Note,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt,
        };
}
