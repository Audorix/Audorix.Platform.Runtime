using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Audorix.Platform.Api.Settings;

public sealed class PlatformCaptchaService(IConfiguration configuration, HttpClient httpClient)
{
    private const string ProviderKey = "Platform:Captcha:Provider";
    public bool IsRequired => !string.IsNullOrWhiteSpace(configuration[ProviderKey]);
    public string Provider => configuration[ProviderKey] ?? string.Empty;
    public string SiteKey => configuration["Platform:Captcha:SiteKey"] ?? string.Empty;
    public bool IsConfigured => Provider.Equals("turnstile", StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(SiteKey) && !string.IsNullOrWhiteSpace(configuration["Platform:Captcha:Secret"]);

    public async Task<bool> ValidateAsync(string? token, string? remoteIp, CancellationToken cancellationToken)
    {
        if (!IsRequired) return true;
        if (!IsConfigured || string.IsNullOrWhiteSpace(token)) return false;
        try
        {
            using var response = await httpClient.PostAsJsonAsync("https://challenges.cloudflare.com/turnstile/v0/siteverify",
                new SiteVerifyRequest(configuration["Platform:Captcha:Secret"]!, token, remoteIp), cancellationToken);
            if (!response.IsSuccessStatusCode) return false;
            var result = await response.Content.ReadFromJsonAsync<SiteVerifyResponse>(cancellationToken: cancellationToken);
            return result?.Success == true;
        }
        catch (HttpRequestException) { return false; }
        catch (System.Text.Json.JsonException) { return false; }
    }

    private sealed record SiteVerifyRequest(
        [property: JsonPropertyName("secret")] string Secret,
        [property: JsonPropertyName("response")] string Response,
        [property: JsonPropertyName("remoteip")] string? RemoteIp);
    private sealed record SiteVerifyResponse([property: JsonPropertyName("success")] bool Success);
}

public static class PlatformCaptchaEndpoints
{
    public static IEndpointRouteBuilder MapPlatformCaptchaEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/platform/captcha/config", (PlatformCaptchaService captcha) =>
            Results.Ok(new { required = captcha.IsRequired, provider = captcha.Provider,
                siteKey = captcha.IsConfigured ? captcha.SiteKey : string.Empty, configured = captcha.IsConfigured }))
            .WithTags("CAPTCHA");
        return endpoints;
    }
}
