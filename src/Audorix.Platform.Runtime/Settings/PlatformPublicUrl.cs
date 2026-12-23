namespace Audorix.Platform.Api.Settings;

internal static class PlatformPublicUrl
{
    public static bool TryGetBaseUri(IConfiguration configuration, IHostEnvironment environment, out Uri baseUri)
    {
        var configuredUrl = configuration["Platform:PublicBaseUrl"];
        if (string.IsNullOrWhiteSpace(configuredUrl) && environment.IsDevelopment()) configuredUrl = "http://localhost:5173/";
        if (!Uri.TryCreate(configuredUrl, UriKind.Absolute, out var parsed) ||
            !string.IsNullOrEmpty(parsed.UserInfo) || !string.IsNullOrEmpty(parsed.Query) || !string.IsNullOrEmpty(parsed.Fragment) ||
            (environment.IsDevelopment() ? parsed.Scheme is not ("http" or "https") : parsed.Scheme != Uri.UriSchemeHttps))
        {
            baseUri = new Uri("about:blank");
            return false;
        }

        baseUri = new UriBuilder(parsed) { Query = string.Empty, Fragment = string.Empty }.Uri;
        return true;
    }
}
