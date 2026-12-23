using System.Security.Cryptography;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Audorix.Platform.Api.Persistence;
using Audorix.Platform.Api.Work;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Billing;

public static class PlatformBillingEndpoints
{
    private const int MaximumWebhookBytes = 256 * 1024;

    public static IEndpointRouteBuilder MapPlatformBillingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var webhook = endpoints.MapGroup("/api/platform/billing/webhooks").WithTags("Billing webhooks");
        webhook.MapPost("/{providerId}", ReceiveWebhookAsync).AllowAnonymous();

        var admin = endpoints.MapGroup("/api/platform/billing").RequireAuthorization("platform.work.manage").WithTags("Billing events");
        admin.MapGet("/providers", (IEnumerable<IPlatformBillingWebhookVerifier> verifiers) => Results.Ok(verifiers
            .Select(item => new { provider = item.ProviderId, configured = item.IsConfigured, state = item.IsConfigured ? "active" : "configuration-needed" })));
        admin.MapGet("/events", async (int? page, int? pageSize, string? state, PlatformDbContext db, CancellationToken ct) =>
        {
            if (!string.IsNullOrWhiteSpace(state) && state is not ("Queued" or "Processed" or "Unmatched"))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["state"] = ["Choose Queued, Processed, or Unmatched."] });
            var currentPage = Math.Clamp(page ?? 1, 1, 1_000_000);
            var take = Math.Clamp(pageSize ?? 25, 1, 100);
            var query = db.PlatformBillingEvents.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(state)) query = query.Where(item => item.State == state);
            var total = await query.CountAsync(ct);
            var items = await query.OrderByDescending(item => item.ReceivedUtc).ThenByDescending(item => item.Id)
                .Skip((currentPage - 1) * take).Take(take)
                .Select(item => new { item.Id, provider = item.ProviderId, eventId = item.EventId, eventType = item.EventType,
                    item.EventCreatedUtc, item.ReceivedUtc, item.ProcessedUtc, item.State, item.PayloadSha256 })
                .ToArrayAsync(ct);
            return Results.Ok(new { page = currentPage, pageSize = take, total, items });
        });
        admin.MapPost("/events/{eventRecordId:guid}/retry", async (Guid eventRecordId, HttpContext context,
            IAntiforgery antiforgery, PlatformDbContext db, CancellationToken ct) =>
        {
            var queue = context.RequestServices.GetService<IPlatformWorkQueue>();
            if (queue is null) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)) return Results.Unauthorized();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var affected = await db.PlatformBillingEvents.Where(item => item.Id == eventRecordId && item.State == "Unmatched")
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.State, "Queued"), ct);
            if (affected == 0)
            {
                var exists = await db.PlatformBillingEvents.AsNoTracking().AnyAsync(item => item.Id == eventRecordId, ct);
                return exists ? Results.Conflict(new { error = "billing-event-not-retryable" }) : Results.NotFound();
            }
            try
            {
                await queue.EnqueueAsync(PlatformBillingEventDispatchHandler.WorkTypeId,
                    PlatformBillingEventEnqueue.CreateWorkPayload(eventRecordId), tenantId: null, ct);
                db.AccessAuditRecords.Add(new AccessAuditRecord
                {
                    Id = Guid.NewGuid(), ActorUserId = actorId, Action = "billing.event.retry-enqueued",
                    TargetType = "billing-event", TargetId = eventRecordId.ToString("D"), DetailsJson = "{}",
                    CreatedUtc = DateTimeOffset.UtcNow
                });
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return Results.Accepted(value: new { eventRecordId, state = "Queued" });
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                await db.PlatformBillingEvents.Where(item => item.Id == eventRecordId && item.State == "Queued")
                    .ExecuteUpdateAsync(update => update.SetProperty(item => item.State, "Unmatched"), CancellationToken.None);
                throw;
            }
        });
        return endpoints;
    }

    private static async Task<IResult> ReceiveWebhookAsync(string providerId, HttpContext context,
        IEnumerable<IPlatformBillingWebhookVerifier> verifiers, PlatformDbContext db,
        IDataProtectionProvider protection, CancellationToken cancellationToken)
    {
        var queue = context.RequestServices.GetService<IPlatformWorkQueue>();
        if (queue is null) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (providerId.Length is < 1 or > 40 || providerId.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_'))
            return Results.NotFound();
        var verifier = verifiers.SingleOrDefault(item => item.ProviderId.Equals(providerId, StringComparison.OrdinalIgnoreCase));
        if (verifier is null) return Results.NotFound();
        if (!verifier.IsConfigured) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (context.Request.ContentLength is > MaximumWebhookBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        if (context.Request.Headers.TryGetValue("Content-Encoding", out var contentEncoding) &&
            contentEncoding.Any(value => !string.IsNullOrWhiteSpace(value) && !value.Equals("identity", StringComparison.OrdinalIgnoreCase)))
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

        var rawBody = await ReadBoundedAsync(context.Request.Body, cancellationToken);
        if (rawBody is null) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        var signatureHeader = providerId.ToLowerInvariant() switch
        {
            "stripe" => context.Request.Headers["Stripe-Signature"].ToString(),
            _ => string.Empty
        };
        if (!verifier.TryVerify(signatureHeader, rawBody, out var verified) || verified is null)
            return Results.BadRequest(new { error = "billing-signature-invalid" });

        if (await db.PlatformBillingEvents.AnyAsync(item => item.ProviderId == verified.Provider && item.EventId == verified.EventId, cancellationToken))
            return Results.Ok(new { received = true, duplicate = true });

        var record = new PlatformBillingEventEntity
        {
            Id = Guid.NewGuid(), ProviderId = verified.Provider, EventId = verified.EventId, EventType = verified.EventType,
            EventCreatedUtc = verified.EventCreatedUtc, ReceivedUtc = DateTimeOffset.UtcNow, State = "Queued",
            PayloadSha256 = Convert.ToHexString(SHA256.HashData(rawBody)),
            ProtectedPayload = protection.CreateProtector("Audorix.Platform.Billing.WebhookPayload.v1").Protect(verified.PayloadJson)
        };
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            db.PlatformBillingEvents.Add(record);
            await queue.EnqueueAsync(PlatformBillingEventDispatchHandler.WorkTypeId,
                PlatformBillingEventEnqueue.CreateWorkPayload(record.Id), tenantId: null, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (await db.PlatformBillingEvents.AsNoTracking().AnyAsync(item =>
                    item.ProviderId == verified.Provider && item.EventId == verified.EventId, cancellationToken))
                return Results.Ok(new { received = true, duplicate = true });
            throw;
        }
        return Results.Accepted(value: new { received = true, duplicate = false, eventId = record.EventId });
    }

    private static async Task<byte[]?> ReadBoundedAsync(Stream body, CancellationToken cancellationToken)
    {
        await using var output = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var read = await body.ReadAsync(buffer, cancellationToken);
            if (read == 0) return output.ToArray();
            if (output.Length + read > MaximumWebhookBytes) return null;
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
    }
}
