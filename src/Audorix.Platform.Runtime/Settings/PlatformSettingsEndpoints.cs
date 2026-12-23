using System.Text.Json;
using Audorix.Platform.Api.Authorization;
using Audorix.Platform.Api.Persistence;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration.CommandLine;
using Microsoft.Extensions.Configuration.EnvironmentVariables;

namespace Audorix.Platform.Api.Settings;

public static class PlatformSettingsEndpoints
{
    public static IEndpointRouteBuilder MapPlatformSettingsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/platform/settings", async (PlatformDbContext db, IConfiguration configuration, PlatformSettingsCatalog catalog, CancellationToken cancellationToken) =>
        {
            var rows = await db.PlatformSettings.AsNoTracking().ToDictionaryAsync(setting => setting.Key, cancellationToken);
            var settings = catalog.Settings.Where(setting => setting.IsPublic).ToDictionary(setting => setting.Key,
                setting => ResolveValue(setting, rows, configuration).Value, StringComparer.OrdinalIgnoreCase);
            return Results.Ok(new { settings });
        }).WithTags("Settings");

        var admin = endpoints.MapGroup("/api/platform/settings/admin").RequireAuthorization("platform.settings.manage").WithTags("Settings");
        admin.MapGet("", async (PlatformDbContext db, IConfiguration configuration, PlatformSettingsCatalog catalog, CancellationToken cancellationToken) =>
        {
            var rows = await db.PlatformSettings.AsNoTracking().ToDictionaryAsync(setting => setting.Key, cancellationToken);
            return Results.Ok(catalog.Settings.Select(setting => new
            {
                setting.Key, setting.NameKey, setting.DescriptionKey,
                Value = ResolveValue(setting, rows, configuration).Value,
                IsLocked = ResolveValue(setting, rows, configuration).IsLocked
            }));
        });

        admin.MapPut("/{key}", async (string key, UpdatePlatformSettingRequest request, HttpContext context,
            IAntiforgery antiforgery, PlatformDbContext db, IConfiguration configuration, PlatformSettingsCatalog catalog) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (request is null || !catalog.TryGet(key, out var definition)) return Results.NotFound(new { error = "unknown-setting" });
            if (IsEnvironmentLocked(definition, configuration)) return Results.Conflict(new { error = "setting-controlled-by-deployment" });
            var validationError = PlatformSettingsCatalog.Validate(definition, request.Value);
            if (validationError is not null) return Results.ValidationProblem(new Dictionary<string, string[]> { [key] = [validationError] });

            var setting = await db.PlatformSettings.SingleOrDefaultAsync(item => item.Key == definition.Key, context.RequestAborted);
            if (setting is null)
            {
                setting = new PlatformSettingEntity { Key = definition.Key };
                db.PlatformSettings.Add(setting);
            }
            setting.ValueJson = JsonSerializer.Serialize(request.Value ?? string.Empty);
            setting.ChangedUtc = DateTimeOffset.UtcNow;
            var actor = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (!Guid.TryParse(actor, out var actorId)) return Results.Unauthorized();
            setting.ChangedByUserId = actorId;
            db.AccessAuditRecords.Add(new AccessAuditRecord
            {
                Id = Guid.NewGuid(), ActorUserId = actorId, Action = "platform.setting.updated",
                TargetType = "setting", TargetId = definition.Key,
                DetailsJson = JsonSerializer.Serialize(new { definition.Key }), CreatedUtc = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync(context.RequestAborted);
            return Results.Ok(new { definition.Key, Value = request.Value ?? string.Empty, isLocked = false });
        });

        return endpoints;
    }

    private static (string Value, bool IsLocked) ResolveValue(
        PlatformSettingDefinition definition,
        IReadOnlyDictionary<string, PlatformSettingEntity> rows,
        IConfiguration configuration)
    {
        if (IsEnvironmentLocked(definition, configuration))
            return (configuration[definition.ConfigurationPath] ?? definition.DefaultValue, true);
        if (rows.TryGetValue(definition.Key, out var stored))
            return (JsonSerializer.Deserialize<string>(stored.ValueJson) ?? definition.DefaultValue, false);
        return (configuration[definition.ConfigurationPath] ?? definition.DefaultValue, false);
    }

    private static bool IsEnvironmentLocked(PlatformSettingDefinition definition, IConfiguration configuration) =>
        configuration is IConfigurationRoot root && root.Providers.Any(provider =>
            (provider is EnvironmentVariablesConfigurationProvider or CommandLineConfigurationProvider) &&
            provider.TryGet(definition.ConfigurationPath, out _));
}

public sealed record UpdatePlatformSettingRequest(string Value);
