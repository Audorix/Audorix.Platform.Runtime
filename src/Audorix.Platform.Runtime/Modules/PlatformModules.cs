using System.Globalization;
using Audorix.Platform.Api.Authorization;
using Audorix.Platform.Api.Features;
using Audorix.Platform.Api.Localization;
using Audorix.Platform.Api.Persistence;
using Audorix.Platform.Api.Profiles;
using Audorix.Platform.Api.Settings;
using Audorix.Platform.Api.Storage;
using Audorix.Platform.Api.Work;
using Audorix.Platform.Api.Notifications;
using Audorix.Platform.Api.Support;
using Audorix.Platform.Api.Billing;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Audorix.Platform.Api.Modules;

internal sealed class PersistencePlatformModule : IPlatformModule
{
    public PlatformModuleDescriptor Descriptor { get; } = new("persistence", "Persistence", []);
    public void RegisterServices(WebApplicationBuilder builder)
    {
        builder.AddPlatformPersistence();
        builder.Services.AddScoped<IPlatformAuditWriter, EfPlatformAuditWriter>();
    }
    public void MapEndpoints(IEndpointRouteBuilder endpoints) { }
}

internal sealed class AccessControlPlatformModule : IPlatformModule
{
    public PlatformModuleDescriptor Descriptor { get; } = new("access-control", "Access control", ["persistence"]);

    public void RegisterServices(WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<PermissionCatalog>(services => PermissionCatalog.CreateDefault(
            services.GetServices<IPlatformPermissionDefinitionSource>()
                .SelectMany(source => source.GetPermissions())));
        builder.Services.AddSingleton<AccessControlEvaluator>();
        builder.Services.AddSingleton<LastAdministratorGuard>();
        builder.Services.AddSingleton<AccessControlEditor>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPlatformAccessEndpoints();
        endpoints.MapGet("/api/platform/permissions/catalog", async (HttpContext context, PermissionCatalog permissions, UserManager<PlatformUser> users) =>
        {
            var culture = await ResolveCulture(context, users);
            var entries = permissions.Permissions.Select(permission => new
            {
                permission.Key,
                Name = permission.GetName(culture),
                Description = permission.GetDescription(culture),
                permission.IsSensitive
            });
            return Results.Ok(new { culture = culture.Name, permissions = entries });
        }).WithTags("Authorization");
    }

    private static async Task<CultureInfo> ResolveCulture(HttpContext context, UserManager<PlatformUser> users)
    {
        var user = context.User.Identity?.IsAuthenticated == true ? await users.GetUserAsync(context.User) : null;
        return PlatformCulture.Resolve(context.Request.Query["culture"], context.Request.Headers.AcceptLanguage, user?.PreferredLanguage);
    }
}

internal sealed class IdentityPlatformModule : IPlatformModule
{
    public PlatformModuleDescriptor Descriptor { get; } = new("identity", "Identity", ["persistence", "access-control", "settings"]);
    public void RegisterServices(WebApplicationBuilder builder)
    {
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("auth-recovery", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 5,
                    Window = TimeSpan.FromMinutes(15),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));
            options.AddPolicy("auth-enrollment", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 5,
                    Window = TimeSpan.FromMinutes(15),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));
            options.AddPolicy("setup-bootstrap", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 5,
                    Window = TimeSpan.FromMinutes(15),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));
        });
    }
    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapPlatformIdentityEndpoints();
}

internal sealed class ProfilePlatformModule : IPlatformModule
{
    public PlatformModuleDescriptor Descriptor { get; } = new("profile", "Profile", ["identity"]);
    public void RegisterServices(WebApplicationBuilder builder) { }
    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapPlatformProfileEndpoints();
}

internal sealed class SettingsPlatformModule : IPlatformModule
{
    public PlatformModuleDescriptor Descriptor { get; } = new("settings", "Settings", ["access-control", "persistence"]);
    public void RegisterServices(WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<PlatformSettingsCatalog>();
        builder.Services.AddSingleton<PlatformProviderCatalog>();
        builder.Services.TryAddSingleton<IPlatformLicenseReadinessProvider, PlatformLicenseConfigurationReadiness>();
        builder.Services.AddSingleton<IPlatformPermissionDefinitionSource, PlatformLicensePermissionDefinitionSource>();
        builder.Services.AddAuthorization(options => options.AddPolicy("platform.license.manage", policy =>
            policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("platform.license.manage"))));
        builder.Services.TryAddSingleton<IPlatformLicenseDocumentStore, PlatformLicenseDocumentStore>();
        builder.Services.TryAddSingleton<IPlatformLicenseDocumentSource>(services =>
            services.GetRequiredService<IPlatformLicenseDocumentStore>());
        var installationId = PlatformLicenseInstallationIdentity.Resolve(builder);
        builder.Services.TryAddSingleton(new PlatformLicenseInstallationIdentity(installationId));
        RegisterConfiguredLicensing(builder, installationId);
        builder.Services.AddHttpClient<HttpPlatformLicenseActivationTransport>(client =>
                client.Timeout = TimeSpan.FromSeconds(20))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        builder.Services.TryAddScoped<IPlatformLicenseActivationTransport>(services =>
            services.GetRequiredService<HttpPlatformLicenseActivationTransport>());
        builder.Services.TryAddSingleton<PlatformLicenseActivationGate>();
        builder.Services.AddScoped<PlatformLicenseActivationService>();
        builder.Services.AddScoped<PlatformEmailService>();
        builder.Services.AddHttpClient<PlatformCaptchaService>();
        builder.Services.AddScoped<PlatformCacheHealthProbe>();
        builder.Services.AddScoped<PlatformAiUsageService>();
        builder.Services.AddHttpClient<AnthropicPlatformAiProvider>(client => client.Timeout = TimeSpan.FromSeconds(45));
        builder.Services.AddHttpClient<OpenAiPlatformProvider>(client => client.Timeout = TimeSpan.FromSeconds(45));
        builder.Services.AddTransient<IPlatformAiProvider>(services => services.GetRequiredService<AnthropicPlatformAiProvider>());
        builder.Services.AddTransient<IPlatformAiProvider>(services => services.GetRequiredService<OpenAiPlatformProvider>());
        builder.Services.AddScoped<PlatformAiProviderRouter>();
        builder.AddPlatformCache();
    }

    private static void RegisterConfiguredLicensing(WebApplicationBuilder builder, string? installationId)
    {
        var licensing = builder.Configuration.GetSection("Licensing");
        var productId = licensing["ProductId"];
        var publicKeys = licensing.GetSection("PublicKeys").GetChildren()
            .Where(item => !string.IsNullOrWhiteSpace(item.Key) && !string.IsNullOrWhiteSpace(item.Value))
            .ToDictionary(item => item.Key, item => item.Value!, StringComparer.Ordinal);
        var validIdentity = IsBoundedLicenseIdentifier(productId, 120) &&
                            IsBoundedLicenseIdentifier(installationId, 160);

        if (validIdentity && publicKeys.Count > 0)
        {
            builder.Services.TryAddSingleton<IPlatformLicensePublicKeyProvider>(
                new PlatformLicensePublicKeySet(publicKeys));
            builder.Services.TryAddSingleton(new PlatformLicenseVerificationOptions(productId!, installationId!));
            builder.Services.TryAddSingleton<SignedPlatformEntitlementService>();
            builder.Services.TryAddSingleton<IPlatformLicenseDocumentVerifier>(services =>
                services.GetRequiredService<SignedPlatformEntitlementService>());
            builder.Services.TryAddSingleton<IPlatformEntitlementService>(services =>
                services.GetRequiredService<SignedPlatformEntitlementService>());
            return;
        }

        builder.Services.TryAddScoped<IPlatformLicenseDocumentVerifier, UnavailablePlatformLicenseDocumentVerifier>();
    }

    private static bool IsBoundedLicenseIdentifier(string? value, int maximumLength) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximumLength && !value.Any(char.IsControl);

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPlatformSettingsEndpoints();
        endpoints.MapPlatformLicenseEndpoints();
        endpoints.MapPlatformProviderEndpoints();
        endpoints.MapPlatformCacheAdminEndpoints();
        endpoints.MapPlatformEmailEndpoints();
        endpoints.MapPlatformCaptchaEndpoints();
        endpoints.MapPlatformAiProviderEndpoints();
    }
}

internal sealed class FeatureCatalogPlatformModule : IPlatformModule
{
    public PlatformModuleDescriptor Descriptor { get; } = new("feature-catalog", "Feature catalog", ["access-control", "identity", "persistence"]);

    public void RegisterServices(WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton(services => FeatureCatalog.CreateDefaultModules(
            services.GetServices<IPlatformModuleDefinitionSource>()));
        builder.Services.AddScoped<FeaturePolicyResolver>();
        builder.Services.AddSingleton(services => FeatureCatalog.CreateDefault(
            services.GetRequiredService<ModuleCatalog>(), services.GetServices<IPlatformFeatureDefinitionSource>()));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/platform/catalog", async (HttpContext context, FeatureCatalog catalog, FeaturePolicyResolver policy,
            ModuleCatalog modules, UserManager<PlatformUser> users, PlatformTenantContext tenantContext) =>
        {
            var culture = await ResolveCulture(context, users);
            Guid? tenantId;
            try { tenantId = await ResolveTenantContextAsync(context, tenantContext); }
            catch (PlatformTenantAccessException) { return Results.Forbid(); }
            var result = new List<ModuleCatalogItem>();
            foreach (var module in modules.Modules)
            {
                var moduleState = await policy.ResolveModuleAsync(module.Id, tenantId, context.RequestAborted);
                if (!moduleState.Visible) continue;
                var moduleFeatures = new List<FeatureCatalogItem>();
                foreach (var feature in catalog.Features.Where(feature => string.Equals(feature.ModuleId, module.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    var state = await policy.ResolveAsync(feature.Id, tenantId, context.RequestAborted);
                    if (state.Visible) moduleFeatures.Add(new FeatureCatalogItem(feature.Id,
                        PlatformCulture.Get(feature.NameKey, culture), PlatformCulture.Get(feature.DescriptionKey, culture), state));
                }
                if (moduleFeatures.Count > 0) result.Add(new ModuleCatalogItem(module.Id,
                    PlatformCulture.Get(module.NameKey, culture), PlatformCulture.Get(module.DescriptionKey, culture), moduleState, moduleFeatures));
            }
            return Results.Ok(new { culture = culture.Name, modules = result });
        }).WithTags("Platform");

        endpoints.MapGet("/api/platform/features/{featureId}", async (string featureId, FeatureCatalog catalog, FeaturePolicyResolver policy,
            HttpContext context, IAccessControlSnapshotStore snapshots, AccessControlEvaluator evaluator, UserManager<PlatformUser> users,
            PlatformTenantContext tenantContext) =>
        {
            if (!catalog.TryGet(featureId, out var feature)) return LocalizedError(context, StatusCodes.Status404NotFound, "feature.notFound");
            Guid? tenantId;
            try { tenantId = await ResolveTenantContextAsync(context, tenantContext); }
            catch (PlatformTenantAccessException) { return Results.Forbid(); }
            if (!(await policy.ResolveAsync(featureId, tenantId, context.RequestAborted)).Enabled) return LocalizedError(context, StatusCodes.Status404NotFound, "feature.unavailable");
            if (feature.RequiredPermissionKey is { } permissionKey)
            {
                if (context.User.Identity?.IsAuthenticated != true) return Results.Unauthorized();
                var userId = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
                if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();
                var snapshot = await snapshots.ReadForUserAsync(userId, context.RequestAborted);
                if (!evaluator.Evaluate(snapshot, new AccessRequest(userId, permissionKey, tenantId?.ToString())).Allowed) return Results.Forbid();
            }
            return Results.Ok(new { id = featureId, message = PlatformCulture.Get("feature.sampleReady", await ResolveCulture(context, users)) });
        }).WithTags("Features");
        endpoints.MapFeaturePolicyEndpoints(endpoints.ServiceProvider.GetRequiredService<ModuleCatalog>(),
            endpoints.ServiceProvider.GetRequiredService<FeatureCatalog>());
    }

    private static async Task<CultureInfo> ResolveCulture(HttpContext context, UserManager<PlatformUser> users)
    {
        var user = context.User.Identity?.IsAuthenticated == true ? await users.GetUserAsync(context.User) : null;
        return PlatformCulture.Resolve(context.Request.Query["culture"], context.Request.Headers.AcceptLanguage, user?.PreferredLanguage);
    }

    private static async Task<Guid?> ResolveTenantContextAsync(HttpContext context, PlatformTenantContext tenantContext)
    {
        if (string.IsNullOrWhiteSpace(context.Request.Headers["X-Tenant-Id"])) return null;
        if (context.User.Identity?.IsAuthenticated != true) return null;
        var rawUserId = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(rawUserId, out var userId)) throw new PlatformTenantAccessException();
        return await tenantContext.ResolveAsync(context, userId, context.RequestAborted);
    }

    private static IResult LocalizedError(HttpContext context, int status, string key)
    {
        var culture = PlatformCulture.Resolve(context.Request.Query["culture"], context.Request.Headers.AcceptLanguage);
        return Results.Problem(statusCode: status, title: PlatformCulture.Get("error.title", culture),
            detail: PlatformCulture.Get(key, culture),
            extensions: new Dictionary<string, object?> { ["requestId"] = context.Response.Headers["X-Request-Id"].ToString() });
    }
}

internal sealed class StoragePlatformModule : IPlatformModule
{
    public PlatformModuleDescriptor Descriptor { get; } = new("storage", "Object storage", ["persistence", "tenants", "access-control"]);
    public void RegisterServices(WebApplicationBuilder builder)
    {
        builder.AddPlatformObjectStorage();
        builder.Services.AddSingleton<IPlatformPermissionDefinitionSource, PlatformStoragePermissionDefinitionSource>();
    }
    public void MapEndpoints(IEndpointRouteBuilder endpoints) { }
}

internal sealed class PlatformNotificationsModule : IPlatformModule
{
    public PlatformModuleDescriptor Descriptor { get; } = new("notifications", "Notifications", ["identity", "persistence"]);
    public void RegisterServices(WebApplicationBuilder builder) => builder.Services.AddScoped<PlatformNotificationService>();
    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapPlatformNotificationEndpoints();
}

internal sealed class PlatformSupportModule : IPlatformModule
{
    public PlatformModuleDescriptor Descriptor { get; } = new("support", "Support", ["tenants", "notifications"]);
    public void RegisterServices(WebApplicationBuilder builder)
    {
        var firstResponseMinutes = ReadSlaMinutes(builder.Configuration, "FirstResponseMinutes", 60);
        var resolutionMinutes = ReadSlaMinutes(builder.Configuration, "ResolutionMinutes", 1_440);
        builder.Services.AddSingleton(new PlatformSupportSlaOptions(firstResponseMinutes, resolutionMinutes));
      builder.Services.AddScoped<IPlatformFileExplorerConnector, SupportAttachmentFileExplorerConnector>();
        var workerSetting = builder.Configuration["Platform:Work:RunWorker"] ?? "true";
        if (workerSetting == "__PRODUCT_WORKER_ENABLED__") workerSetting = "true";
        if (bool.TryParse(workerSetting, out var runWorker) && runWorker)
            builder.Services.AddHostedService<PlatformSupportSlaWorker>();
    }
    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapPlatformSupportEndpoints();

    private static int ReadSlaMinutes(IConfiguration configuration, string key, int fallback)
    {
        var raw = configuration[$"Platform:Support:Sla:{key}"];
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        if (!int.TryParse(raw, out var value) || value is < 1 or > 525_600)
            throw new InvalidOperationException($"Platform:Support:Sla:{key} must be between 1 and 525600 minutes.");
        return value;
    }
}

internal sealed class PlatformBillingModule : IPlatformModule
{
    public PlatformModuleDescriptor Descriptor { get; } = new("billing", "Billing events", ["persistence"]);
    public void RegisterServices(WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<IPlatformBillingWebhookVerifier, StripePlatformBillingWebhookVerifier>();
        builder.Services.AddHttpClient<IPlatformStripeCheckoutService, StripeCheckoutSessionService>();
        builder.AddPlatformWorkHandler<PlatformBillingEventDispatchHandler>();
    }
    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapPlatformBillingEndpoints();
}

internal sealed class HealthPlatformModule : IPlatformModule
{
    public PlatformModuleDescriptor Descriptor { get; } = new("health", "Health", ["persistence", "storage", "settings"]);
    public void RegisterServices(WebApplicationBuilder builder) { }
    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/health/live", () => Results.Ok(new { status = "ok" })).WithTags("Health");
        endpoints.MapGet("/health/ready", async (PlatformDbContext db, PlatformObjectStorageProviderRegistry storageProviders,
            PlatformCacheHealthProbe cacheHealth, CancellationToken cancellationToken) =>
        {
            var databaseReady = await db.Database.CanConnectAsync(cancellationToken);
            var storage = storageProviders.Default;
            var storageReady = await storage.CheckHealthAsync(cancellationToken);
            var (cacheReady, cacheState) = await cacheHealth.CheckAsync(cancellationToken);
            return databaseReady && storageReady && cacheReady
                ? Results.Ok(new { status = "ready", database = "ready", storage = storage.ProviderId, cache = cacheState })
                : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "A required platform dependency is unavailable",
                    extensions: new Dictionary<string, object?>
                    {
                        ["database"] = databaseReady ? "ready" : "unavailable",
                        ["storage"] = storageReady ? storage.ProviderId : "unavailable",
                        ["cache"] = cacheState
                    });
        })
            .WithTags("Health");
    }
}
