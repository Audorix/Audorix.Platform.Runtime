using Audorix.Platform.Api.Persistence;
using System.Text.Json;

namespace Audorix.Platform.Api.Work;

public sealed record ClaimedPlatformWorkItem(Guid Id, Guid? TenantId, string WorkType, string PayloadJson,
    int Attempt, int MaxAttempts, Guid LeaseToken);

public sealed record PlatformWorkContext(Guid WorkItemId, Guid? TenantId, int Attempt, string PayloadJson);

public interface IPlatformWorkHandler
{
    string WorkType { get; }
    /// <summary>Optional feature catalog ID. Disabled features are prevented from dispatching queued work.</summary>
    string? RequiredFeatureId => null;
    Task HandleAsync(PlatformWorkContext context, CancellationToken cancellationToken);
}

/// <summary>
/// Enqueue writes through the host DbContext, so callers can include a work item in their own EF transaction
/// as a transactional outbox record. Payloads must contain identifiers, not secrets or large file contents.
/// </summary>
public interface IPlatformWorkQueue
{
    Task<Guid> EnqueueAsync(string workType, string payloadJson, Guid? tenantId, CancellationToken cancellationToken,
        DateTimeOffset? availableUtc = null);
    Task<ClaimedPlatformWorkItem?> TryClaimAsync(string workerId, CancellationToken cancellationToken);
    Task<bool> RenewLeaseAsync(Guid id, Guid leaseToken, CancellationToken cancellationToken);
    Task CompleteAsync(Guid id, Guid leaseToken, CancellationToken cancellationToken);
    Task FailAsync(Guid id, Guid leaseToken, string reasonCode, bool permanent, CancellationToken cancellationToken);
}

public static class PlatformWorkQueueExtensions
{
    /// <summary>Deserializes a handler payload into its host-owned contract type.</summary>
    public static TPayload DeserializePayload<TPayload>(this PlatformWorkContext context) where TPayload : notnull =>
        JsonSerializer.Deserialize<TPayload>(context.PayloadJson) ??
        throw new JsonException($"The payload for work item '{context.WorkItemId}' did not contain a {typeof(TPayload).Name} value.");

    /// <summary>Schedules a one-shot work item for the specified UTC instant.</summary>
    public static Task<Guid> EnqueueAtAsync(this IPlatformWorkQueue queue, string workType, string payloadJson,
        Guid? tenantId, DateTimeOffset availableUtc, CancellationToken cancellationToken) =>
        queue.EnqueueAsync(workType, payloadJson, tenantId, cancellationToken, availableUtc);

    /// <summary>Serializes a small host-owned payload and enqueues it using the platform's validated JSON queue.</summary>
    public static Task<Guid> EnqueueAsync<TPayload>(this IPlatformWorkQueue queue, string workType, TPayload payload,
        Guid? tenantId, CancellationToken cancellationToken, DateTimeOffset? availableUtc = null)
        where TPayload : notnull =>
        queue.EnqueueAsync(workType, JsonSerializer.Serialize(payload), tenantId, cancellationToken, availableUtc);

    /// <summary>Serializes and schedules a small host-owned payload for one UTC instant.</summary>
    public static Task<Guid> EnqueueAtAsync<TPayload>(this IPlatformWorkQueue queue, string workType, TPayload payload,
        Guid? tenantId, DateTimeOffset availableUtc, CancellationToken cancellationToken)
        where TPayload : notnull =>
        queue.EnqueueAsync(workType, JsonSerializer.Serialize(payload), tenantId, cancellationToken, availableUtc);
}

public static class PlatformWorkHandlerRegistration
{
    /// <summary>Registers a product-owned durable work handler in the host's modular monolith.</summary>
    public static WebApplicationBuilder AddPlatformWorkHandler<THandler>(this WebApplicationBuilder builder)
        where THandler : class, IPlatformWorkHandler
    {
        builder.Services.AddScoped<IPlatformWorkHandler, THandler>();
        return builder;
    }
}
