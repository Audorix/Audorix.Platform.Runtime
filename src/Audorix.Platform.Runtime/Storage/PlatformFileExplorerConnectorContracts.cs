namespace Audorix.Platform.Api.Storage;

/// <summary>Provider-owned item metadata. IDs must be stable opaque values, unique within the provider.</summary>
public sealed record PlatformExternalFileItem(string Id, string Name, string Kind, string? ContentType,
    long? Length, DateTimeOffset? ModifiedUtc, string? FolderId);

public sealed record PlatformExternalFilePage(string FolderId, string FolderName, int Page, int PageSize,
    int Total, IReadOnlyList<PlatformExternalFileItem> Items);
public sealed record PlatformExternalFolder(string Id, string Name, string? ParentFolderId);
public sealed record PlatformFileExplorerCapabilities(bool Upload = false, bool CreateFolder = false,
    bool MoveFile = false, bool MoveFolder = false, bool RenameFile = false, bool RenameFolder = false,
    bool DeleteFile = false, bool DeleteFolder = false);

/// <summary>
/// Connects an external repository to the optional explorer module. The host enforces tenant file permissions
/// before invoking operations; implementations must still scope every call to tenantId and validate opaque IDs.
/// </summary>
public interface IPlatformFileExplorerConnector
{
    string ProviderId { get; }
    string DisplayName { get; }
    PlatformFileExplorerCapabilities Capabilities { get; }
    Task<bool> IsSourceVisibleAsync(Guid tenantId, CancellationToken cancellationToken);
    string GetRootFolderId(Guid tenantId);
    Task<PlatformExternalFolder?> GetFolderAsync(Guid tenantId, string folderId, CancellationToken cancellationToken);
    Task<PlatformExternalFileItem?> GetItemAsync(Guid tenantId, string itemId, CancellationToken cancellationToken);
    Task<PlatformExternalFilePage?> ListAsync(Guid tenantId, string folderId, string? search, int page, int pageSize, CancellationToken cancellationToken);
    Task<Stream?> OpenReadAsync(Guid tenantId, string itemId, CancellationToken cancellationToken);
    Task<bool> UploadAsync(Guid tenantId, string folderId, string name, string contentType, Stream content, CancellationToken cancellationToken);
    Task<bool> CreateFolderAsync(Guid tenantId, string parentFolderId, string name, CancellationToken cancellationToken);
    Task<bool> RenameFolderAsync(Guid tenantId, string folderId, string name, CancellationToken cancellationToken);
    Task<bool> MoveFolderAsync(Guid tenantId, string folderId, string destinationFolderId, CancellationToken cancellationToken);
    Task<bool> DeleteFolderAsync(Guid tenantId, string folderId, CancellationToken cancellationToken);
    Task<bool> MoveAsync(Guid tenantId, string itemId, string destinationFolderId, CancellationToken cancellationToken);
    Task<bool> RenameAsync(Guid tenantId, string itemId, string name, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(Guid tenantId, string itemId, CancellationToken cancellationToken);
}
