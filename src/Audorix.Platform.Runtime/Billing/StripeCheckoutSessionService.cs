using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Audorix.Platform.Api.Settings;

namespace Audorix.Platform.Api.Billing;

public sealed record PlatformStripeCheckoutLineItem(string PriceId, long Quantity = 1);

/// <summary>
/// Product-owned code supplies its approved Stripe price IDs, return paths and idempotency key.
/// Plans, price selection, customer-to-tenant mapping and fulfillment stay in the product module.
/// </summary>
public sealed record PlatformStripeCheckoutRequest(
    string Mode,
    IReadOnlyList<PlatformStripeCheckoutLineItem> LineItems,
    string SuccessPath,
    string CancelPath,
    string IdempotencyKey,
    string? ClientReferenceId = null,
    string? CustomerEmail = null,
    string? CustomerId = null,
    IReadOnlyDictionary<string, string>? Metadata = null);

public sealed record PlatformStripeCheckoutSession(string SessionId, Uri CheckoutUrl, DateTimeOffset? ExpiresUtc);

public interface IPlatformStripeCheckoutService
{
    bool IsConfigured { get; }
    Task<PlatformStripeCheckoutSession> CreateSessionAsync(PlatformStripeCheckoutRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class StripeCheckoutSessionService(HttpClient httpClient, IConfiguration configuration,
    IHostEnvironment environment) : IPlatformStripeCheckoutService
{
    private const string SessionEndpoint = "https://api.stripe.com/v1/checkout/sessions";
    private const string SessionIdPlaceholder = "{CHECKOUT_SESSION_ID}";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(configuration["Platform:Billing:Stripe:SecretKey"]);

    public async Task<PlatformStripeCheckoutSession> CreateSessionAsync(PlatformStripeCheckoutRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var secretKey = configuration["Platform:Billing:Stripe:SecretKey"];
        if (string.IsNullOrWhiteSpace(secretKey))
            throw new InvalidOperationException("Stripe API access is not configured.");

        ValidateRequest(request);
        if (!PlatformPublicUrl.TryGetBaseUri(configuration, environment, out var baseUri))
            throw new InvalidOperationException("Platform:PublicBaseUrl must be configured as a valid public HTTPS URL before creating checkout sessions.");

        var fields = new List<KeyValuePair<string, string>>
        {
            new("mode", request.Mode),
            new("success_url", GetSuccessUrl(baseUri, request.SuccessPath)),
            new("cancel_url", ResolveReturnUrl(baseUri, request.CancelPath, requireSessionId: false).AbsoluteUri)
        };
        if (!string.IsNullOrWhiteSpace(request.ClientReferenceId)) fields.Add(new("client_reference_id", request.ClientReferenceId));
        if (!string.IsNullOrWhiteSpace(request.CustomerEmail)) fields.Add(new("customer_email", request.CustomerEmail));
        if (!string.IsNullOrWhiteSpace(request.CustomerId)) fields.Add(new("customer", request.CustomerId));
        for (var index = 0; index < request.LineItems.Count; index++)
        {
            fields.Add(new($"line_items[{index}][price]", request.LineItems[index].PriceId));
            fields.Add(new($"line_items[{index}][quantity]", request.LineItems[index].Quantity.ToString(CultureInfo.InvariantCulture)));
        }
        if (request.Metadata is not null)
            foreach (var (key, value) in request.Metadata)
                fields.Add(new($"metadata[{key}]", value));

        using var message = new HttpRequestMessage(HttpMethod.Post, SessionEndpoint);
        message.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{secretKey}:")));
        message.Headers.Add("Idempotency-Key", request.IdempotencyKey);
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        message.Content = new FormUrlEncodedContent(fields);

        using var response = await httpClient.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new PlatformStripeCheckoutException((int)response.StatusCode);

        try
        {
            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken),
                cancellationToken: cancellationToken);
            var root = document.RootElement;
            var sessionId = root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null;
            var urlText = root.TryGetProperty("url", out var url) && url.ValueKind == JsonValueKind.String ? url.GetString() : null;
            if (string.IsNullOrWhiteSpace(sessionId) || !Uri.TryCreate(urlText, UriKind.Absolute, out var checkoutUrl) ||
                checkoutUrl.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(checkoutUrl.UserInfo))
                throw new PlatformStripeCheckoutException((int)response.StatusCode);

            DateTimeOffset? expiresUtc = root.TryGetProperty("expires_at", out var expires) && expires.TryGetInt64(out var unixSeconds)
                ? DateTimeOffset.FromUnixTimeSeconds(unixSeconds) : null;
            return new PlatformStripeCheckoutSession(sessionId, checkoutUrl, expiresUtc);
        }
        catch (JsonException exception)
        {
            throw new PlatformStripeCheckoutException((int)response.StatusCode, exception);
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new PlatformStripeCheckoutException((int)response.StatusCode, exception);
        }
    }

    private static void ValidateRequest(PlatformStripeCheckoutRequest request)
    {
        if (request.Mode is not ("payment" or "subscription"))
            throw new ArgumentException("Checkout mode must be payment or subscription.", nameof(request));
        if (request.LineItems is null || request.LineItems.Count is < 1 or > 100 ||
            request.LineItems.Any(item => item is null || string.IsNullOrWhiteSpace(item.PriceId) || item.PriceId.Length > 255 || item.Quantity is < 1 or > 999999))
            throw new ArgumentException("Checkout requires between 1 and 100 valid line items.", nameof(request));
        if (request.Mode == "subscription" && request.LineItems.Any(item => item.Quantity < 1))
            throw new ArgumentException("Subscription line item quantities must be positive.", nameof(request));
        if (!IsSafeIdempotencyKey(request.IdempotencyKey))
            throw new ArgumentException("Provide a stable idempotency key of 1-255 visible ASCII characters.", nameof(request));
        if (!string.IsNullOrWhiteSpace(request.CustomerEmail) && !string.IsNullOrWhiteSpace(request.CustomerId))
            throw new ArgumentException("Supply either a Stripe customer ID or an email address, not both.", nameof(request));
        if (request.ClientReferenceId?.Length > 200 || request.CustomerEmail?.Length > 320 || request.CustomerId?.Length > 255)
            throw new ArgumentException("A checkout customer or reference field exceeds its supported length.", nameof(request));
        if (request.Metadata is { Count: > 50 } || request.Metadata?.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Key.Length > 40 || pair.Value is null || pair.Value.Length > 500) == true)
            throw new ArgumentException("Checkout metadata supports at most 50 entries with keys up to 40 and values up to 500 characters.", nameof(request));
        ValidateReturnPath(request.SuccessPath, requireSessionId: true);
        ValidateReturnPath(request.CancelPath, requireSessionId: false);
    }

    private static bool IsSafeIdempotencyKey(string? key) => !string.IsNullOrWhiteSpace(key) && key.Length <= 255 &&
        key.All(character => character is >= (char)33 and <= (char)126);

    private static void ValidateReturnPath(string? path, bool requireSessionId)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 2048 || !path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal) ||
            path.Contains('\\') || path.Any(char.IsControl) || path.Contains('#') ||
            !Uri.TryCreate(path, UriKind.Relative, out _) ||
            (requireSessionId && !path.Contains(SessionIdPlaceholder, StringComparison.Ordinal)))
            throw new ArgumentException(requireSessionId
                ? $"Return paths must be local application paths; success path must include {SessionIdPlaceholder}."
                : "Return paths must be local application paths.");
    }

    private static Uri ResolveReturnUrl(Uri baseUri, string path, bool requireSessionId)
    {
        ValidateReturnPath(path, requireSessionId);
        if (!Uri.TryCreate(baseUri, path, out var result) || result.Scheme != baseUri.Scheme || result.Authority != baseUri.Authority)
            throw new ArgumentException("A checkout return path escaped the configured public base URL.");
        return result;
    }

    private static string GetSuccessUrl(Uri baseUri, string path) =>
        ResolveReturnUrl(baseUri, path, requireSessionId: true).AbsoluteUri
            .Replace("%7BCHECKOUT_SESSION_ID%7D", SessionIdPlaceholder, StringComparison.OrdinalIgnoreCase);
}

public sealed class PlatformStripeCheckoutException(int providerStatusCode, Exception? innerException = null)
    : Exception("Stripe could not create the checkout session. Provider response details are not exposed.", innerException)
{
    public int ProviderStatusCode { get; } = providerStatusCode;
}
