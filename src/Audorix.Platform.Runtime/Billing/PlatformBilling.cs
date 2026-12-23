using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Audorix.Platform.Api.Persistence;
using Audorix.Platform.Api.Work;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Billing;

public sealed record VerifiedPlatformBillingEvent(string Provider, string EventId, string EventType,
    DateTimeOffset? EventCreatedUtc, string PayloadJson);

public interface IPlatformBillingWebhookVerifier
{
    string ProviderId { get; }
    bool IsConfigured { get; }
    bool TryVerify(string signatureHeader, ReadOnlySpan<byte> rawBody, out VerifiedPlatformBillingEvent? billingEvent);
}

/// <summary>Verifies Stripe snapshot webhook signatures against the exact request bytes.</summary>
public sealed class StripePlatformBillingWebhookVerifier(IConfiguration configuration) : IPlatformBillingWebhookVerifier
{
    private static readonly TimeSpan SignatureTolerance = TimeSpan.FromMinutes(5);
    public string ProviderId => "stripe";
    public bool IsConfigured => Secrets.Count > 0;

    private IReadOnlyList<string> Secrets
    {
        get
        {
            var values = configuration.GetSection("Platform:Billing:Stripe:WebhookSecrets").GetChildren()
                .Select(item => item.Value).OfType<string>().Where(value => !string.IsNullOrWhiteSpace(value)).ToList();
            var combined = configuration["Platform:Billing:Stripe:WebhookSecrets"];
            if (!string.IsNullOrWhiteSpace(combined)) values.AddRange(combined.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            return values.Distinct(StringComparer.Ordinal).ToArray();
        }
    }

    public bool TryVerify(string signatureHeader, ReadOnlySpan<byte> rawBody, out VerifiedPlatformBillingEvent? billingEvent)
    {
        billingEvent = null;
        if (!TryReadSignature(signatureHeader, out var timestamp, out var signatures)) return false;
        var nowSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var toleranceSeconds = (long)SignatureTolerance.TotalSeconds;
        if (timestamp < nowSeconds - toleranceSeconds || timestamp > nowSeconds + toleranceSeconds) return false;

        var body = Encoding.UTF8.GetString(rawBody);
        var signedPayload = Encoding.UTF8.GetBytes($"{timestamp}.{body}");
        var matched = false;
        foreach (var secret in Secrets)
        {
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            var expected = hmac.ComputeHash(signedPayload);
            foreach (var signature in signatures)
            {
                try
                {
                    var supplied = Convert.FromHexString(signature);
                    if (supplied.Length == expected.Length && CryptographicOperations.FixedTimeEquals(supplied, expected)) matched = true;
                }
                catch (FormatException) { }
            }
        }
        if (!matched) return false;

        try
        {
            using var json = JsonDocument.Parse(rawBody.ToArray());
            var root = json.RootElement;
            var eventId = root.TryGetProperty("id", out var idValue) && idValue.ValueKind == JsonValueKind.String ? idValue.GetString() : null;
            var eventType = root.TryGetProperty("type", out var typeValue) && typeValue.ValueKind == JsonValueKind.String ? typeValue.GetString() : null;
            if (string.IsNullOrWhiteSpace(eventId) || eventId.Length > 200 ||
                string.IsNullOrWhiteSpace(eventType) || eventType.Length > 200) return false;
            DateTimeOffset? createdUtc = root.TryGetProperty("created", out var createdValue) && createdValue.TryGetInt64(out var created)
                ? DateTimeOffset.FromUnixTimeSeconds(created) : null;
            billingEvent = new VerifiedPlatformBillingEvent(ProviderId, eventId, eventType, createdUtc, body);
            return true;
        }
        catch (JsonException) { return false; }
        catch (ArgumentOutOfRangeException) { return false; }
    }

    private static bool TryReadSignature(string value, out long timestamp, out List<string> signatures)
    {
        timestamp = 0;
        signatures = [];
        var timestampCount = 0;
        foreach (var item in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = item.Split('=', 2, StringSplitOptions.TrimEntries);
            if (pair.Length != 2) continue;
            if (pair[0] == "t")
            {
                timestampCount++;
                if (!long.TryParse(pair[1], System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out timestamp)) return false;
            }
            else if (pair[0] == "v1" && pair[1].Length == 64) signatures.Add(pair[1]);
        }
        return timestampCount == 1 && signatures.Count > 0;
    }
}

public sealed record PlatformBillingEvent(Guid Id, string Provider, string EventId, string EventType,
    DateTimeOffset? EventCreatedUtc, DateTimeOffset ReceivedUtc, string PayloadJson);

/// <summary>Product modules own billing meaning; handlers must make side effects idempotent by provider + event ID.</summary>
public interface IPlatformBillingEventHandler
{
    bool CanHandle(string provider, string eventType);
    Task HandleAsync(PlatformBillingEvent billingEvent, CancellationToken cancellationToken);
}

public sealed class PlatformBillingEventDispatchHandler(PlatformDbContext db,
    IEnumerable<IPlatformBillingEventHandler> handlers, IDataProtectionProvider protection) : IPlatformWorkHandler
{
    public const string WorkTypeId = "platform.billing.event";
    private readonly IDataProtector _protector = protection.CreateProtector("Audorix.Platform.Billing.WebhookPayload.v1");
    public string WorkType => WorkTypeId;

    public async Task HandleAsync(PlatformWorkContext context, CancellationToken cancellationToken)
    {
        var work = JsonSerializer.Deserialize<PlatformBillingEventWorkPayload>(context.PayloadJson)
            ?? throw new InvalidOperationException("The billing event work reference is invalid.");
        var row = await db.PlatformBillingEvents.SingleOrDefaultAsync(item => item.Id == work.EventRecordId, cancellationToken)
            ?? throw new InvalidOperationException("The billing event record is unavailable.");
        if (row.State == "Processed") return;
        var eventData = new PlatformBillingEvent(row.Id, row.ProviderId, row.EventId, row.EventType,
            row.EventCreatedUtc, row.ReceivedUtc, _protector.Unprotect(row.ProtectedPayload));
        var matchingHandlers = handlers.Where(handler => handler.CanHandle(row.ProviderId, row.EventType)).ToArray();
        if (matchingHandlers.Length == 0)
        {
            row.State = "Unmatched";
            row.ProcessedUtc = null;
            await db.SaveChangesAsync(cancellationToken);
            return;
        }
        foreach (var handler in matchingHandlers)
            await handler.HandleAsync(eventData, cancellationToken);
        row.State = "Processed";
        row.ProcessedUtc = DateTimeOffset.UtcNow;
        row.ProtectedPayload = string.Empty;
        await db.SaveChangesAsync(cancellationToken);
    }

}

internal sealed record PlatformBillingEventWorkPayload(Guid EventRecordId);

internal static class PlatformBillingEventEnqueue
{
    public static string CreateWorkPayload(Guid eventRecordId) => JsonSerializer.Serialize(new PlatformBillingEventWorkPayload(eventRecordId));
}
