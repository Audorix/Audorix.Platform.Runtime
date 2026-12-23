using System.Security.Claims;
using Audorix.Platform.Api.Authorization;
using Audorix.Platform.Api.Persistence;
using Audorix.Platform.Api.Storage;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Support;

/// <summary>Read-only explorer view of support attachments, gated by support conversation access.</summary>
public sealed class SupportAttachmentFileExplorerConnector(
    PlatformDbContext db,
    PlatformObjectStorageService objectStorage,
    IAccessControlSnapshotStore snapshots,
    AccessControlEvaluator evaluator,
    IHttpContextAccessor httpContextAccessor) : IPlatformFileExplorerConnector
{
    private const string RootId = "support-root";
    private const string ConversationPrefix = "c-";
    private const string AttachmentPrefix = "a-";

    public string ProviderId => "support-attachments";
    public string DisplayName => "Support attachments";
    public PlatformFileExplorerCapabilities Capabilities { get; } = new();

    public string GetRootFolderId(Guid tenantId) => RootId;

    public async Task<bool> IsSourceVisibleAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId)) return false;
        if (await HasViewAllAsync(userId, tenantId, cancellationToken)) return true;
        return await db.SupportConversations.AsNoTracking().AnyAsync(item => item.TenantId == tenantId &&
            item.RequesterUserId == userId, cancellationToken);
    }

    public async Task<PlatformExternalFolder?> GetFolderAsync(Guid tenantId, string folderId, CancellationToken cancellationToken)
    {
        if (folderId == RootId)
            return await IsSourceVisibleAsync(tenantId, cancellationToken)
                ? new PlatformExternalFolder(RootId, "Support conversations", null) : null;
        if (!TryParseConversationId(folderId, out var conversationId)) return null;
        var conversation = await db.SupportConversations.AsNoTracking().SingleOrDefaultAsync(item =>
            item.Id == conversationId && item.TenantId == tenantId, cancellationToken);
        if (conversation is null || !await CanAccessAsync(conversation, tenantId, cancellationToken)) return null;
        return new(folderId, conversation.Subject, RootId);
    }

    public async Task<PlatformExternalFileItem?> GetItemAsync(Guid tenantId, string itemId, CancellationToken cancellationToken)
    {
        if (!TryParseAttachmentId(itemId, out var attachmentId)) return null;
        var row = await (from attachment in db.SupportAttachments.AsNoTracking()
            join conversation in db.SupportConversations.AsNoTracking() on attachment.ConversationId equals conversation.Id
            where attachment.Id == attachmentId && conversation.TenantId == tenantId
            select new { attachment, conversation }).SingleOrDefaultAsync(cancellationToken);
        if (row is null || !await CanAccessAsync(row.conversation, tenantId, cancellationToken)) return null;
        return ToExplorerItem(row.attachment);
    }

    public async Task<PlatformExternalFilePage?> ListAsync(Guid tenantId, string folderId, string? search, int page,
        int pageSize, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId)) return null;
        var viewAll = await HasViewAllAsync(userId, tenantId, cancellationToken);
        if (folderId == RootId)
        {
            var conversations = db.SupportConversations.AsNoTracking().Where(item => item.TenantId == tenantId);
            if (!viewAll) conversations = conversations.Where(item => item.RequesterUserId == userId);
            if (!string.IsNullOrWhiteSpace(search)) conversations = conversations.Where(item => item.Subject.Contains(search));
            var total = await conversations.CountAsync(cancellationToken);
            var rows = await conversations.OrderByDescending(item => item.UpdatedUtc).ThenBy(item => item.Id)
                .Skip((page - 1) * pageSize).Take(pageSize)
                .Select(item => new { item.Id, item.Subject, item.UpdatedUtc }).ToArrayAsync(cancellationToken);
            var items = rows.Select(item => new PlatformExternalFileItem(ConversationId(item.Id), item.Subject, "folder",
                null, null, item.UpdatedUtc, RootId)).ToArray();
            return new(RootId, "Support conversations", page, pageSize, total, items);
        }

        if (!TryParseConversationId(folderId, out var conversationId)) return null;
        var conversation = await db.SupportConversations.AsNoTracking().SingleOrDefaultAsync(item =>
            item.Id == conversationId && item.TenantId == tenantId, cancellationToken);
        if (conversation is null || !await CanAccessAsync(conversation, tenantId, cancellationToken)) return null;
        var attachments = db.SupportAttachments.AsNoTracking().Where(item => item.ConversationId == conversationId);
        if (!string.IsNullOrWhiteSpace(search)) attachments = attachments.Where(item => item.FileName.Contains(search));
        var attachmentCount = await attachments.CountAsync(cancellationToken);
        var attachmentRows = await attachments.OrderByDescending(item => item.CreatedUtc).ThenBy(item => item.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(cancellationToken);
        return new(folderId, conversation.Subject, page, pageSize, attachmentCount,
            attachmentRows.Select(ToExplorerItem).ToArray());
    }

    public async Task<Stream?> OpenReadAsync(Guid tenantId, string itemId, CancellationToken cancellationToken)
    {
        if (!TryParseAttachmentId(itemId, out var attachmentId)) return null;
        var row = await (from attachment in db.SupportAttachments.AsNoTracking()
            join conversation in db.SupportConversations.AsNoTracking() on attachment.ConversationId equals conversation.Id
            where attachment.Id == attachmentId && conversation.TenantId == tenantId
            select new { attachment.StoredObjectId, conversation }).SingleOrDefaultAsync(cancellationToken);
        if (row is null || !await CanAccessAsync(row.conversation, tenantId, cancellationToken)) return null;
        return await objectStorage.OpenReadAsync(tenantId, row.StoredObjectId, cancellationToken);
    }

    public Task<bool> UploadAsync(Guid tenantId, string folderId, string name, string contentType, Stream content, CancellationToken cancellationToken) => Task.FromResult(false);
    public Task<bool> CreateFolderAsync(Guid tenantId, string parentFolderId, string name, CancellationToken cancellationToken) => Task.FromResult(false);
    public Task<bool> RenameFolderAsync(Guid tenantId, string folderId, string name, CancellationToken cancellationToken) => Task.FromResult(false);
    public Task<bool> MoveFolderAsync(Guid tenantId, string folderId, string destinationFolderId, CancellationToken cancellationToken) => Task.FromResult(false);
    public Task<bool> DeleteFolderAsync(Guid tenantId, string folderId, CancellationToken cancellationToken) => Task.FromResult(false);
    public Task<bool> MoveAsync(Guid tenantId, string itemId, string destinationFolderId, CancellationToken cancellationToken) => Task.FromResult(false);
    public Task<bool> RenameAsync(Guid tenantId, string itemId, string name, CancellationToken cancellationToken) => Task.FromResult(false);
    public Task<bool> DeleteAsync(Guid tenantId, string itemId, CancellationToken cancellationToken) => Task.FromResult(false);

    private async Task<bool> CanAccessAsync(SupportConversationEntity conversation, Guid tenantId, CancellationToken ct)
    {
        if (conversation.TenantId != tenantId || !TryGetUserId(out var userId)) return false;
        return conversation.RequesterUserId == userId || await HasViewAllAsync(userId, tenantId, ct);
    }

    private async Task<bool> HasViewAllAsync(Guid userId, Guid tenantId, CancellationToken ct)
    {
        var snapshot = await snapshots.ReadForUserAsync(userId.ToString(), ct);
        return evaluator.Evaluate(snapshot, new AccessRequest(userId.ToString(), "support.conversations.view", tenantId.ToString())).Allowed ||
               evaluator.Evaluate(snapshot, new AccessRequest(userId.ToString(), "support.conversations.manage", tenantId.ToString())).Allowed;
    }

    private bool TryGetUserId(out Guid userId)
    {
        var value = httpContextAccessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier) ??
                    httpContextAccessor.HttpContext?.User.FindFirstValue("sub");
        return Guid.TryParse(value, out userId);
    }

    private static PlatformExternalFileItem ToExplorerItem(SupportAttachmentEntity attachment) => new(
        AttachmentId(attachment.Id), attachment.FileName, "file", attachment.ContentType,
        attachment.Length, attachment.CreatedUtc, ConversationId(attachment.ConversationId));

    private static string ConversationId(Guid id) => ConversationPrefix + id.ToString("N");
    private static string AttachmentId(Guid id) => AttachmentPrefix + id.ToString("N");

    private static bool TryParseConversationId(string value, out Guid id)
    {
        id = Guid.Empty;
        return value.StartsWith(ConversationPrefix, StringComparison.Ordinal) &&
               Guid.TryParseExact(value[ConversationPrefix.Length..], "N", out id);
    }

    private static bool TryParseAttachmentId(string value, out Guid id)
    {
        id = Guid.Empty;
        return value.StartsWith(AttachmentPrefix, StringComparison.Ordinal) &&
               Guid.TryParseExact(value[AttachmentPrefix.Length..], "N", out id);
    }
}
