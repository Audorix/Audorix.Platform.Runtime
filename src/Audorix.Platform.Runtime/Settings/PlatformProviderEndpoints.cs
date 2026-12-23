using Audorix.Platform.Api.Authorization;

namespace Audorix.Platform.Api.Settings;

public static class PlatformProviderEndpoints
{
    public static IEndpointRouteBuilder MapPlatformProviderEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/platform/providers/admin", async (IConfiguration configuration,
            PlatformProviderCatalog catalog, ExternalAuthenticationCatalog externalAuthentication, PlatformEmailService email,
            PlatformCaptchaService captcha, PlatformAiProviderRouter aiRouter, CancellationToken cancellationToken) =>
        {
            var (smtpSettings, hasPassword, _) = await email.GetEffectiveAsync(cancellationToken);
            var providers = catalog.Describe(configuration, externalAuthentication, smtpSettings, hasPassword,
                captcha.IsConfigured, aiRouter.IsConfigured);
            return Results.Ok(new { providers });
        }).RequireAuthorization("platform.settings.manage").WithTags("Providers");

        return endpoints;
    }
}
