using System.Security.Claims;
using System.Text.Json;
using Audorix.Platform.Api.Authorization;
using Audorix.Platform.Api.Modules;
using Audorix.Platform.Api.Persistence;
using Audorix.Platform.Api.Storage;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Http.Features;

namespace Audorix.Platform.Api.Support;

public static class PlatformSupportEndpoints
{
    public static IEndpointRouteBuilder MapPlatformSupportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api/support/conversations").RequireAuthorization().WithTags("Support");

        api.MapGet("/sla", async (HttpContext context, PlatformDbContext db, PlatformTenantContext tenantContext,
            IAccessControlSnapshotStore snapshots, AccessControlEvaluator evaluator, CancellationToken ct) =>
        {
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Unauthorized();
            var tenantId = await tenantContext.ResolveAsync(context, userId, ct);
            if (!await HasPermission(snapshots, evaluator, userId, "support.conversations.manage", tenantId, ct)) return Results.Forbid();
            var query = db.SupportConversations.AsNoTracking().AsQueryable();
            if (tenantId is not null) query = query.Where(item => item.TenantId == tenantId);
            var now = DateTimeOffset.UtcNow;
            var counts = await query.GroupBy(_ => 1).Select(group => new
            {
                Open = group.Count(item => item.Status != SupportConversationStatus.Closed),
                FirstResponseBreached = group.Count(item => item.FirstResponseBreachedUtc != null),
                ResolutionBreached = group.Count(item => item.ResolutionBreachedUtc != null),
                FirstResponseOverdue = group.Count(item => item.FirstResponseDueUtc <= now && item.FirstResponseUtc == null && item.FirstResponseBreachedUtc == null),
                ResolutionOverdue = group.Count(item => item.ResolutionDueUtc <= now && item.Status != SupportConversationStatus.Closed && item.ResolutionBreachedUtc == null)
            }).SingleOrDefaultAsync(ct);
            return Results.Ok(counts ?? new { Open = 0, FirstResponseBreached = 0, ResolutionBreached = 0, FirstResponseOverdue = 0, ResolutionOverdue = 0 });
        }).WithName("GetSupportSlaSummary");

        api.MapGet("/agents", async (HttpContext context, PlatformDbContext db, PlatformTenantContext tenantContext,
            IAccessControlSnapshotStore snapshots, AccessControlEvaluator evaluator, CancellationToken ct) =>
        {
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)) return Results.Unauthorized();
            var tenantId = await tenantContext.ResolveAsync(context, actorId, ct);
            var users = await db.Users.AsNoTracking().Where(user => user.IsActive).OrderBy(user => user.DisplayName).Take(500).ToArrayAsync(ct);
            var agents = new List<object>();
            foreach (var user in users)
            {
                if (await HasPermission(snapshots, evaluator, user.Id, "support.conversations.view", tenantId, ct) ||
                    await HasPermission(snapshots, evaluator, user.Id, "support.conversations.manage", tenantId, ct))
                    agents.Add(new { user.Id, user.DisplayName, user.Email });
            }
            return Results.Ok(agents);
        })
            .RequireAuthorization("support.conversations.manage");

        api.MapGet("", async (string? status, int? page, int? pageSize, HttpContext context,
            PlatformDbContext db, PlatformTenantContext tenantContext, IAccessControlSnapshotStore snapshots,
            AccessControlEvaluator evaluator, CancellationToken ct) =>
        {
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Unauthorized();
            var tenantId = await tenantContext.ResolveAsync(context, userId, ct);
            if (!TryStatus(status, out var selectedStatus)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["status"] = ["Choose a valid support status."] });
            var canViewAll = await HasPermission(snapshots, evaluator, userId, "support.conversations.view", tenantId, ct) ||
                             await HasPermission(snapshots, evaluator, userId, "support.conversations.manage", tenantId, ct);
            var query = db.SupportConversations.AsNoTracking().AsQueryable();
            if (tenantId is not null) query = query.Where(item => item.TenantId == tenantId);
            else if (!canViewAll) query = query.Where(item => item.TenantId == null && item.RequesterUserId == userId);
            if (!canViewAll) query = query.Where(item => item.RequesterUserId == userId);
            if (selectedStatus is not null) query = query.Where(item => item.Status == selectedStatus);

            context.Response.Headers.CacheControl = "no-store";
            var currentPage = Math.Clamp(page ?? 1, 1, 1_000_000);
            var take = Math.Clamp(pageSize ?? 25, 1, 100);
            var total = await query.CountAsync(ct);
            var rows = await query.OrderByDescending(item => item.UpdatedUtc).ThenByDescending(item => item.Id)
                .Skip((currentPage - 1) * take).Take(take)
                .Select(item => new { item.Id, item.RequesterUserId, item.TenantId, item.AssignedToUserId, item.Subject,
                    Status = item.Status.ToString(), item.CreatedUtc, item.UpdatedUtc, item.FirstResponseDueUtc,
                    item.ResolutionDueUtc, item.FirstResponseUtc, item.FirstResponseBreachedUtc, item.ResolutionBreachedUtc })
                .ToArrayAsync(ct);
            return Results.Ok(new { page = currentPage, pageSize = take, total, items = rows });
        });

        api.MapPost("", async (CreateSupportConversationRequest request, HttpContext context, IAntiforgery antiforgery,
            PlatformDbContext db, PlatformTenantContext tenantContext, PlatformSupportSlaOptions sla, CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Unauthorized();
            if (string.IsNullOrWhiteSpace(request.Subject) || request.Subject.Trim().Length > 180 ||
                string.IsNullOrWhiteSpace(request.Message) || request.Message.Trim().Length > 8000)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["conversation"] = ["Subject and message are required and must fit the allowed lengths."] });

            var tenantId = await tenantContext.ResolveAsync(context, userId, ct);
            var now = DateTimeOffset.UtcNow;
            var conversation = new SupportConversationEntity
            {
                Id = Guid.NewGuid(), RequesterUserId = userId, TenantId = tenantId,
                Subject = request.Subject.Trim(), Status = SupportConversationStatus.Open, CreatedUtc = now, UpdatedUtc = now,
                FirstResponseDueUtc = now.AddMinutes(sla.FirstResponseMinutes),
                ResolutionDueUtc = now.AddMinutes(sla.ResolutionMinutes)
            };
            db.SupportConversations.Add(conversation);
            db.SupportMessages.Add(new SupportMessageEntity
            {
                Id = Guid.NewGuid(), ConversationId = conversation.Id, AuthorUserId = userId,
                Body = request.Message.Trim(), CreatedUtc = now
            });
            db.AccessAuditRecords.Add(Audit(userId, tenantId, "support.conversation.created", conversation.Id, now));
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/support/conversations/{conversation.Id}", new { conversation.Id, status = conversation.Status.ToString() });
        });

        api.MapGet("/{conversationId:guid}", async (Guid conversationId, HttpContext context, PlatformDbContext db,
            PlatformTenantContext tenantContext, IAccessControlSnapshotStore snapshots, AccessControlEvaluator evaluator,
            CancellationToken ct) =>
        {
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Unauthorized();
            var tenantId = await tenantContext.ResolveAsync(context, userId, ct);
            var conversation = await db.SupportConversations.AsNoTracking().SingleOrDefaultAsync(item => item.Id == conversationId, ct);
            if (conversation is null) return Results.NotFound();
            var canManage = await HasPermission(snapshots, evaluator, userId, "support.conversations.manage", tenantId, ct);
            var canViewAll = await HasPermission(snapshots, evaluator, userId, "support.conversations.view", tenantId, ct) || canManage;
            if (tenantId is not null && conversation.TenantId != tenantId) return Results.NotFound();
            if (!canViewAll && (conversation.RequesterUserId != userId || conversation.TenantId != tenantId)) return Results.NotFound();
            context.Response.Headers.CacheControl = "no-store";
            var messages = await db.SupportMessages.AsNoTracking().Where(item => item.ConversationId == conversationId)
                .OrderBy(item => item.CreatedUtc).Select(item => new { item.Id, item.AuthorUserId, item.Body, item.CreatedUtc }).ToArrayAsync(ct);
            var attachments = await db.SupportAttachments.AsNoTracking().Where(item => item.ConversationId == conversationId)
                .OrderBy(item => item.CreatedUtc).Select(item => new { item.Id, item.FileName, item.ContentType, item.Length, item.CreatedUtc,
                    CanDelete = canManage || item.UploadedByUserId == userId }).ToArrayAsync(ct);
            return Results.Ok(new { conversation = new { conversation.Id, conversation.RequesterUserId, conversation.TenantId,
                conversation.AssignedToUserId, conversation.Subject, Status = conversation.Status.ToString(), conversation.CreatedUtc, conversation.UpdatedUtc }, messages, attachments });
        });

        api.MapPost("/{conversationId:guid}/attachments", async (Guid conversationId, HttpContext context,
            IAntiforgery antiforgery, PlatformDbContext db, PlatformTenantContext tenantContext,
            IAccessControlSnapshotStore snapshots, AccessControlEvaluator evaluator,
            PlatformObjectStorageService objectStorage, CancellationToken ct) =>
        {
            const long maximumBytes = 10 * 1024 * 1024;
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Unauthorized();
            var requestLimit = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (requestLimit is { IsReadOnly: false }) requestLimit.MaxRequestBodySize = maximumBytes + 1024 * 1024;
            if (context.Request.ContentLength is > maximumBytes + 1024 * 1024) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            var form = await context.Request.ReadFormAsync(ct);
            if (form.Files.Count != 1) return Results.ValidationProblem(new Dictionary<string, string[]> { ["file"] = ["Attach exactly one file per upload."] });
            var file = form.Files[0];
            var fileName = Path.GetFileName(file.FileName).Trim();
            if (file.Length is <= 0 or > maximumBytes || string.IsNullOrWhiteSpace(fileName) || fileName.Length > 180 || fileName.Any(char.IsControl))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["file"] = ["The file must have a name and be no larger than 10 MiB."] });

            var tenantId = await tenantContext.ResolveAsync(context, userId, ct);
            var conversation = await db.SupportConversations.SingleOrDefaultAsync(item => item.Id == conversationId, ct);
            if (conversation is null || (tenantId is not null && conversation.TenantId != tenantId)) return Results.NotFound();
            var canManage = await HasPermission(snapshots, evaluator, userId, "support.conversations.manage", tenantId, ct);
            if (!canManage && (conversation.RequesterUserId != userId || conversation.TenantId != tenantId)) return Results.NotFound();
            if (conversation.Status == SupportConversationStatus.Closed && !canManage) return Results.Conflict(new { error = "conversation-closed" });

            var contentType = SafeAttachmentContentType(file.ContentType);
            var objectId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            await using (var stream = file.OpenReadStream())
                await objectStorage.StoreAsync(conversation.TenantId, objectId, contentType, stream, ct);
            var attachment = new SupportAttachmentEntity
            {
                Id = Guid.NewGuid(), ConversationId = conversationId, StoredObjectId = objectId,
                UploadedByUserId = userId, FileName = fileName, ContentType = contentType,
                Length = file.Length, CreatedUtc = now
            };
            try
            {
                db.SupportAttachments.Add(attachment);
                conversation.UpdatedUtc = now;
                db.AccessAuditRecords.Add(Audit(userId, tenantId, "support.attachment.uploaded", attachment.Id, now));
                await db.SaveChangesAsync(ct);
            }
            catch
            {
                await objectStorage.DeleteAsync(conversation.TenantId, objectId, CancellationToken.None);
                throw;
            }
            return Results.Created($"/api/support/conversations/{conversationId}/attachments/{attachment.Id}",
                new { attachment.Id, attachment.FileName, attachment.ContentType, attachment.Length, attachment.CreatedUtc });
        });

        api.MapGet("/{conversationId:guid}/attachments/{attachmentId:guid}", async (Guid conversationId, Guid attachmentId,
            HttpContext context, PlatformDbContext db, PlatformTenantContext tenantContext,
            IAccessControlSnapshotStore snapshots, AccessControlEvaluator evaluator,
            PlatformObjectStorageService objectStorage, CancellationToken ct) =>
        {
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Unauthorized();
            var tenantId = await tenantContext.ResolveAsync(context, userId, ct);
            var row = await (from attachment in db.SupportAttachments.AsNoTracking()
                join conversation in db.SupportConversations.AsNoTracking() on attachment.ConversationId equals conversation.Id
                where attachment.Id == attachmentId && attachment.ConversationId == conversationId
                select new { attachment.StoredObjectId, attachment.FileName, attachment.ContentType, conversation.TenantId, conversation.RequesterUserId }).SingleOrDefaultAsync(ct);
            if (row is null || (tenantId is not null && row.TenantId != tenantId)) return Results.NotFound();
            var canViewAll = await HasPermission(snapshots, evaluator, userId, "support.conversations.view", tenantId, ct) ||
                             await HasPermission(snapshots, evaluator, userId, "support.conversations.manage", tenantId, ct);
            if (!canViewAll && (row.RequesterUserId != userId || row.TenantId != tenantId)) return Results.NotFound();
            var stream = await objectStorage.OpenReadAsync(row.TenantId, row.StoredObjectId, ct);
            if (stream is null) return Results.NotFound();
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(stream, row.ContentType, row.FileName, enableRangeProcessing: false);
        });

        api.MapDelete("/{conversationId:guid}/attachments/{attachmentId:guid}", async (Guid conversationId, Guid attachmentId,
            HttpContext context, IAntiforgery antiforgery, PlatformDbContext db, PlatformTenantContext tenantContext,
            IAccessControlSnapshotStore snapshots, AccessControlEvaluator evaluator,
            PlatformObjectStorageService objectStorage, CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Unauthorized();
            var tenantId = await tenantContext.ResolveAsync(context, userId, ct);
            var row = await (from attachment in db.SupportAttachments
                join conversation in db.SupportConversations on attachment.ConversationId equals conversation.Id
                where attachment.Id == attachmentId && attachment.ConversationId == conversationId
                select new { attachment, conversation.TenantId, conversation.RequesterUserId }).SingleOrDefaultAsync(ct);
            if (row is null || (tenantId is not null && row.TenantId != tenantId)) return Results.NotFound();
            var canManage = await HasPermission(snapshots, evaluator, userId, "support.conversations.manage", tenantId, ct);
            if (!canManage && (row.RequesterUserId != userId || row.TenantId != tenantId || row.attachment.UploadedByUserId != userId)) return Results.NotFound();
            await objectStorage.DeleteAsync(row.TenantId, row.attachment.StoredObjectId, ct);
            db.SupportAttachments.Remove(row.attachment);
            db.AccessAuditRecords.Add(Audit(userId, tenantId, "support.attachment.deleted", attachmentId, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        api.MapPost("/{conversationId:guid}/messages", async (Guid conversationId, SupportMessageRequest request,
            HttpContext context, IAntiforgery antiforgery, PlatformDbContext db, PlatformTenantContext tenantContext,
            IAccessControlSnapshotStore snapshots, AccessControlEvaluator evaluator, CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Unauthorized();
            if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Trim().Length > 8000)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["message"] = ["Message is required and must be at most 8000 characters."] });
            var tenantId = await tenantContext.ResolveAsync(context, userId, ct);
            var conversation = await db.SupportConversations.SingleOrDefaultAsync(item => item.Id == conversationId, ct);
            if (conversation is null) return Results.NotFound();
            var canManage = await HasPermission(snapshots, evaluator, userId, "support.conversations.manage", tenantId, ct);
            if ((tenantId is not null && conversation.TenantId != tenantId) ||
                (!canManage && (conversation.RequesterUserId != userId || conversation.TenantId != tenantId))) return Results.NotFound();
            if (conversation.Status == SupportConversationStatus.Closed && !canManage) return Results.Conflict(new { error = "conversation-closed" });

            var now = DateTimeOffset.UtcNow;
            db.SupportMessages.Add(new SupportMessageEntity { Id = Guid.NewGuid(), ConversationId = conversationId,
                AuthorUserId = userId, Body = request.Message.Trim(), CreatedUtc = now });
            conversation.UpdatedUtc = now;
            if (canManage) conversation.Status = SupportConversationStatus.WaitingForCustomer;
            else conversation.Status = SupportConversationStatus.Open;
            if (canManage && conversation.FirstResponseUtc is null) conversation.FirstResponseUtc = now;
            if (canManage && conversation.RequesterUserId != userId)
            {
                db.PlatformNotifications.Add(new PlatformNotificationEntity
                {
                    Id = Guid.NewGuid(), UserId = conversation.RequesterUserId, Kind = "support.reply",
                    Title = "Support replied", Body = $"There is a new reply to: {conversation.Subject}",
                    TargetUrl = $"/?view=support&conversationId={conversationId:D}", CreatedUtc = now
                });
            }
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/support/conversations/{conversationId}", new { conversationId, status = conversation.Status.ToString() });
        });

        api.MapPut("/{conversationId:guid}/assignment", async (Guid conversationId, SupportAssignmentRequest request,
            HttpContext context, IAntiforgery antiforgery, PlatformDbContext db, PlatformTenantContext tenantContext,
            CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)) return Results.Unauthorized();
            var tenantId = await tenantContext.ResolveAsync(context, actorId, ct);
            var conversation = await db.SupportConversations.SingleOrDefaultAsync(item => item.Id == conversationId, ct);
            if (conversation is null || (tenantId is not null && conversation.TenantId != tenantId)) return Results.NotFound();
            if (request.AssignedToUserId is { } assignee && !await db.Users.AnyAsync(user => user.Id == assignee && user.IsActive, ct))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["assignedToUserId"] = ["Choose an active user."] });
            conversation.AssignedToUserId = request.AssignedToUserId;
            conversation.UpdatedUtc = DateTimeOffset.UtcNow;
            db.AccessAuditRecords.Add(Audit(actorId, tenantId, "support.conversation.assigned", conversationId, conversation.UpdatedUtc));
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { conversationId, conversation.AssignedToUserId });
        }).RequireAuthorization("support.conversations.manage");

        api.MapPut("/{conversationId:guid}/status", async (Guid conversationId, SupportStatusRequest request,
            HttpContext context, IAntiforgery antiforgery, PlatformDbContext db, PlatformTenantContext tenantContext,
            CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)) return Results.Unauthorized();
            if (!TryStatus(request.Status, out var status) || status is null)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["status"] = ["Choose a valid support status."] });
            var tenantId = await tenantContext.ResolveAsync(context, actorId, ct);
            var conversation = await db.SupportConversations.SingleOrDefaultAsync(item => item.Id == conversationId, ct);
            if (conversation is null || (tenantId is not null && conversation.TenantId != tenantId)) return Results.NotFound();
            var previous = conversation.Status;
            conversation.Status = status.Value;
            conversation.UpdatedUtc = DateTimeOffset.UtcNow;
            db.AccessAuditRecords.Add(new AccessAuditRecord { Id = Guid.NewGuid(), ActorUserId = actorId, TenantId = tenantId,
                Action = "support.conversation.status.changed", TargetType = "support-conversation", TargetId = conversationId.ToString("D"),
                DetailsJson = JsonSerializer.Serialize(new { from = previous.ToString(), to = status.Value.ToString() }), CreatedUtc = conversation.UpdatedUtc });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { conversationId, status = conversation.Status.ToString() });
        }).RequireAuthorization("support.conversations.manage");

        return endpoints;
    }

    private static AccessAuditRecord Audit(Guid actorId, Guid? tenantId, string action, Guid targetId, DateTimeOffset now) =>
        new() { Id = Guid.NewGuid(), ActorUserId = actorId, TenantId = tenantId, Action = action,
            TargetType = "support-conversation", TargetId = targetId.ToString("D"), DetailsJson = "{}", CreatedUtc = now };

    private static string SafeAttachmentContentType(string? value) => value?.Split(';', 2)[0].Trim().ToLowerInvariant() switch
    {
        "application/pdf" => "application/pdf",
        "text/plain" => "text/plain",
        "text/csv" => "text/csv",
        "image/png" => "image/png",
        "image/jpeg" => "image/jpeg",
        "image/gif" => "image/gif",
        "image/webp" => "image/webp",
        _ => "application/octet-stream"
    };

    private static async Task<bool> HasPermission(IAccessControlSnapshotStore snapshots, AccessControlEvaluator evaluator,
        Guid userId, string permission, Guid? tenantId, CancellationToken ct)
    {
        var snapshot = await snapshots.ReadForUserAsync(userId.ToString(), ct);
        return evaluator.Evaluate(snapshot, new AccessRequest(userId.ToString(), permission, tenantId?.ToString())).Allowed;
    }

    private static bool TryStatus(string? value, out SupportConversationStatus? status)
    {
        status = null;
        if (string.IsNullOrWhiteSpace(value)) return true;
        if (!Enum.TryParse<SupportConversationStatus>(value, true, out var parsed) || !Enum.IsDefined(parsed)) return false;
        status = parsed;
        return true;
    }
}

public sealed record CreateSupportConversationRequest(string Subject, string Message);
public sealed record SupportMessageRequest(string Message);
public sealed record SupportAssignmentRequest(Guid? AssignedToUserId);
public sealed record SupportStatusRequest(string Status);
