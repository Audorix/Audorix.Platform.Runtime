using Audorix.Platform.Api.Authorization;

namespace Audorix.Platform.Api.Settings;

public sealed record PlatformProviderSecretStatus(string Key, bool Configured);

public sealed record PlatformProviderStatus(
    string Capability,
    string Provider,
    string State,
    string Summary,
    IReadOnlyList<string> ConfigurationKeys,
    IReadOnlyList<PlatformProviderSecretStatus> Secrets);

public sealed class PlatformProviderCatalog
{
    public IReadOnlyList<PlatformProviderStatus> Describe(IConfiguration configuration, ExternalAuthenticationCatalog externalAuthentication,
        PlatformSmtpSettings? smtpSettings, bool smtpHasPassword, bool captchaAdapterConfigured, bool aiProviderConfigured)
    {
        var captchaProvider = configuration["Platform:Captcha:Provider"];
        var captchaSiteKey = configuration["Platform:Captcha:SiteKey"];
        var captchaSecret = configuration["Platform:Captcha:Secret"];
        var cacheProvider = configuration["Platform:Cache:Provider"];
        var oidcClientSecretConfigured = externalAuthentication.Providers.Count > 0;
        var databaseConnectionConfigured = !string.IsNullOrWhiteSpace(configuration.GetConnectionString("PlatformDatabase"));
        var stripeWebhookSecretConfigured = configuration.GetSection("Platform:Billing:Stripe:WebhookSecrets").GetChildren()
            .Any(item => !string.IsNullOrWhiteSpace(item.Value)) || !string.IsNullOrWhiteSpace(configuration["Platform:Billing:Stripe:WebhookSecrets"]);
        var stripeApiSecretConfigured = !string.IsNullOrWhiteSpace(configuration["Platform:Billing:Stripe:SecretKey"]);

        return
        [
            new("Email", "smtp",
                smtpSettings is null ? "not-configured" : "active",
                smtpSettings is null ? "The in-process SMTP adapter is registered; configure a host and sender to enable delivery." : "Outbound email is sent by the SMTP adapter in this API host.",
                ["Platform:Email:Smtp:Host", "Platform:Email:Smtp:Port", "Platform:Email:Smtp:FromAddress"],
                [new("Platform:Email:Smtp:Username", smtpSettings is not null && !string.IsNullOrWhiteSpace(smtpSettings.Username)), new("Platform:Email:Smtp:Password", smtpHasPassword)]),
            new("CAPTCHA", string.IsNullOrWhiteSpace(captchaProvider) ? "none" : captchaProvider,
                string.IsNullOrWhiteSpace(captchaProvider) ? "not-configured" : captchaAdapterConfigured ? "active" : "configuration-needed",
                captchaAdapterConfigured ? "Cloudflare Turnstile tokens are verified by the identity module before password sign-in." : "Configure the Turnstile provider, site key, and secret to enable sign-in challenge validation.",
                ["Platform:Captcha:Provider", "Platform:Captcha:SiteKey"], [new("Platform:Captcha:Secret", !string.IsNullOrWhiteSpace(captchaSecret))]),
            new("Cache", string.IsNullOrWhiteSpace(cacheProvider) ? "none" : cacheProvider,
                string.IsNullOrWhiteSpace(cacheProvider) || cacheProvider.Equals("none", StringComparison.OrdinalIgnoreCase) ? "not-configured" :
                    cacheProvider.Equals("redis", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(configuration["Platform:Cache:Connection"]) ? "active" :
                    cacheProvider.Equals("memory", StringComparison.OrdinalIgnoreCase) ? "active" : "configuration-needed",
                cacheProvider?.Equals("redis", StringComparison.OrdinalIgnoreCase) == true ? "Redis distributed cache is registered in this API host." :
                    cacheProvider?.Equals("memory", StringComparison.OrdinalIgnoreCase) == true ? "Distributed cache abstraction is registered with process-local memory for development." :
                    "No distributed cache adapter is enabled.",
                ["Platform:Cache:Provider", "Platform:Cache:Connection", "Platform:Cache:InstanceName"], [new("Platform:Cache:Password", !string.IsNullOrWhiteSpace(configuration["Platform:Cache:Password"]))]),
            new("Queue", "database", "active",
                "The EF-backed durable queue runs in this API host as part of the modular monolith.",
                ["Platform:Work:RunWorker"], []),
            new("Logging", "microsoft-extensions-logging", "active",
                "Logging uses the ASP.NET Core host logging pipeline and its configured providers.",
                ["Logging:LogLevel:Default"], []),
            new("Database", configuration["Platform:Database:Provider"] ?? (databaseConnectionConfigured ? "postgresql" : "sqlite-development"), "active",
                "The persistence module uses the selected EF Core provider within this API process.",
                ["Platform:Database:Provider", "ConnectionStrings:PlatformDatabase"], [new("ConnectionStrings:PlatformDatabase", databaseConnectionConfigured)]),
            new("Storage", configuration["Platform:Storage:Provider"] ?? "local-directory", "active",
                "The local-directory object storage adapter is registered in-process.",
                ["Platform:Storage:Provider", "Platform:Storage:LocalDirectory:Path"], []),
            new("Payments", stripeWebhookSecretConfigured || stripeApiSecretConfigured ? "stripe" : "none",
                stripeWebhookSecretConfigured && stripeApiSecretConfigured ? "active" : "configuration-needed",
                stripeWebhookSecretConfigured && stripeApiSecretConfigured ? "Stripe Checkout session creation and signed webhook intake are available to in-process product modules." :
                    "Configure Stripe:SecretKey for Checkout and Stripe:WebhookSecrets for signed event intake; only the configured capabilities are active.",
                ["Platform:Billing:Stripe:SecretKey", "Platform:Billing:Stripe:WebhookSecrets"],
                [new("Platform:Billing:Stripe:SecretKey", stripeApiSecretConfigured), new("Platform:Billing:Stripe:WebhookSecrets", stripeWebhookSecretConfigured)]),
            new("External authentication", externalAuthentication.Providers.Count == 0 ? "none" : "openid-connect",
                externalAuthentication.Providers.Count == 0 ? "not-configured" : "active",
                $"{externalAuthentication.Providers.Count} host-wide OpenID Connect provider(s) are registered.",
                ["Platform:Authentication:OpenIdConnect"], [new("Platform:Authentication:OpenIdConnect:*:ClientSecret", oidcClientSecretConfigured)]),
            new("AI", configuration["Platform:AI:Provider"] ?? "none",
                string.IsNullOrWhiteSpace(configuration["Platform:AI:Provider"]) ? "not-configured" : aiProviderConfigured ? "active" : "configuration-needed",
                aiProviderConfigured ? "The selected AI provider is registered in-process; administrators can run an explicit connection check." : "Configure a supported provider, API key, and model to enable AI capabilities.",
                ["Platform:AI:Provider", "Platform:AI:FallbackProviders", "Platform:AI:Anthropic:Model", "Platform:AI:OpenAI:Model"],
                [new("Platform:AI:Anthropic:ApiKey", !string.IsNullOrWhiteSpace(configuration["Platform:AI:Anthropic:ApiKey"])),
                 new("Platform:AI:OpenAI:ApiKey", !string.IsNullOrWhiteSpace(configuration["Platform:AI:OpenAI:ApiKey"]))])
        ];
    }
}
