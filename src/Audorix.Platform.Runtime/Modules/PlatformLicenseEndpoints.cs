using System.Security.Claims;
using Audorix.Platform.Api.Authorization;
using Audorix.Platform.Api.Localization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;

namespace Audorix.Platform.Api.Modules;

public sealed record ActivatePlatformLicenseRequest(string? ActivationCode);

public sealed class PlatformLicensePermissionDefinitionSource : IPlatformPermissionDefinitionSource
{
    public IEnumerable<PermissionDefinition> GetPermissions() =>
    [
        new PermissionDefinition("platform.license.manage", "permission.license.manage.name",
            "permission.license.manage.description", true)
    ];
}

public sealed class UnavailablePlatformLicenseDocumentVerifier : IPlatformLicenseDocumentVerifier
{
    public ValueTask<PlatformLicenseDocumentValidationResult> ValidateAsync(string? signedDocument,
        CancellationToken cancellationToken) => ValueTask.FromResult(
        PlatformLicenseDocumentValidationResult.Deny(PlatformEntitlementDenialReason.ValidationUnavailable));
}

public sealed class UnavailablePlatformLicenseActivationTransport : IPlatformLicenseActivationTransport
{
    public ValueTask<string> ActivateAsync(PlatformLicenseActivationExchange request, CancellationToken cancellationToken) =>
        ValueTask.FromException<string>(new InvalidOperationException("Online licensing transport is not configured."));
}

public sealed record PlatformLicenseReadiness(bool CanActivate, IReadOnlyList<string> SetupIssues);

public sealed class PlatformLicenseInstallationIdentity(string? value)
{
    public string? Value { get; } = value;

    public static string? Resolve(WebApplicationBuilder builder)
    {
        var licensing = builder.Configuration.GetSection("Licensing");
        var configured = licensing["InstallationId"];
        if (!string.IsNullOrWhiteSpace(configured)) return configured;
        if (!IsBoundedIdentifier(licensing["ProductId"], 120)) return null;

        var keyDirectory = builder.Configuration["Platform:Security:DataProtectionKeyDirectory"];
        if (string.IsNullOrWhiteSpace(keyDirectory))
        {
            if (!builder.Environment.IsDevelopment()) return null;
            keyDirectory = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "data-protection-keys");
        }

        Directory.CreateDirectory(keyDirectory);
        var configuredPath = licensing["InstallationIdPath"];
        var identityPath = Path.GetFullPath(string.IsNullOrWhiteSpace(configuredPath)
            ? Path.Combine(keyDirectory, "platform-installation.id")
            : configuredPath);
        Directory.CreateDirectory(Path.GetDirectoryName(identityPath)!);
        if (File.Exists(identityPath)) return ReadIdentity(identityPath);

        var temporaryPath = identityPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporaryPath, "inst-" + Guid.NewGuid().ToString("N"));
            try { File.Move(temporaryPath, identityPath); }
            catch (IOException) when (File.Exists(identityPath)) { }
            return ReadIdentity(identityPath);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private static string ReadIdentity(string path)
    {
        var identity = File.ReadAllText(path).Trim();
        if (!IsBoundedIdentifier(identity, 160))
            throw new InvalidDataException("The persisted license installation identity is invalid.");
        return identity;
    }

    private static bool IsBoundedIdentifier(string? value, int maximumLength) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximumLength && !value.Any(char.IsControl);
}

public interface IPlatformLicenseReadinessProvider
{
    PlatformLicenseReadiness GetStatus();
}

/// <summary>Returns safe setup flags without exposing endpoint values, public keys or license material.</summary>
public sealed class PlatformLicenseConfigurationReadiness(IConfiguration configuration, IHostEnvironment environment,
    PlatformLicenseInstallationIdentity installationIdentity)
    : IPlatformLicenseReadinessProvider
{
    public PlatformLicenseReadiness GetStatus()
    {
        var issues = new List<string>();
        var licensing = configuration.GetSection("Licensing");
        if (!IsBoundedIdentifier(licensing["ProductId"], 120)) issues.Add("product-id");
        if (!IsBoundedIdentifier(installationIdentity.Value, 160)) issues.Add("installation-id");
        if (!Uri.TryCreate(licensing["ActivationEndpoint"], UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(endpoint.UserInfo) ||
            !string.IsNullOrEmpty(endpoint.Fragment)) issues.Add("activation-endpoint");

        var publicKeys = licensing.GetSection("PublicKeys").GetChildren()
            .Select(item => item.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToArray();
        if (publicKeys.Length == 0 || publicKeys.Any(value => value!.Length > 16 * 1024 ||
                !value.StartsWith("-----BEGIN PUBLIC KEY-----", StringComparison.Ordinal)))
            issues.Add("public-keys");

        if (!environment.IsDevelopment() &&
            string.IsNullOrWhiteSpace(configuration["Platform:Security:DataProtectionKeyDirectory"]))
            issues.Add("data-protection-key-ring");

        return new PlatformLicenseReadiness(issues.Count == 0, issues);
    }

    private static bool IsBoundedIdentifier(string? value, int maximumLength) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximumLength && !value.Any(char.IsControl);
}

public static class PlatformLicenseEndpoints
{
    public static IEndpointRouteBuilder MapPlatformLicenseEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var admin = endpoints.MapGroup("/api/platform/license")
            .RequireAuthorization("platform.license.manage")
            .WithTags("Platform Licensing");

        admin.MapGet("", async Task<IResult> (IPlatformLicenseDocumentSource store, IPlatformLicenseDocumentVerifier verifier,
            IPlatformLicenseReadinessProvider readinessService,
            CancellationToken cancellationToken) =>
        {
            var readiness = readinessService.GetStatus();
            string? signedDocument;
            try
            {
                signedDocument = await store.ReadSignedLicenseAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                return Results.Ok(new { state = "unavailable", licenseId = (string?)null,
                    updatesThroughUtc = (DateTimeOffset?)null, reasonCode = "storage-unavailable",
                    entitlements = Array.Empty<object>(), readiness });
            }

            if (string.IsNullOrWhiteSpace(signedDocument))
                return Results.Ok(new { state = "not-activated", licenseId = (string?)null, updatesThroughUtc = (DateTimeOffset?)null,
                    entitlements = Array.Empty<object>(), readiness });

            PlatformLicenseDocumentValidationResult validation;
            try { validation = await verifier.ValidateAsync(signedDocument, cancellationToken); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch
            {
                return Results.Ok(new { state = "unavailable", licenseId = (string?)null,
                    updatesThroughUtc = (DateTimeOffset?)null, reasonCode = "validation-unavailable",
                    entitlements = Array.Empty<object>(), readiness });
            }

            if (!validation.IsValid)
            {
                var state = validation.DenialReason == PlatformEntitlementDenialReason.ValidationUnavailable
                    ? "unavailable" : "invalid";
                return Results.Ok(new
                {
                    state, licenseId = (string?)null, updatesThroughUtc = (DateTimeOffset?)null,
                    reasonCode = validation.DenialReason?.ToString(), entitlements = Array.Empty<object>(), readiness
                });
            }

            var claims = validation.Claims!;
            var updatesStatus = claims.UpdatesThroughUtc switch
            {
                null => "unspecified",
                { } through when through > DateTimeOffset.UtcNow => "included",
                _ => "renewal-due"
            };
            return Results.Ok(new
            {
                state = "active", claims.LicenseId, claims.LicenseExpiresUtc, claims.UpdatesThroughUtc,
                updatesStatus, readiness,
                entitlements = claims.Entitlements.Select(item => new
                {
                    item.EntitlementId, scope = item.Scope.ToString().ToLowerInvariant(),
                    tenantCount = item.TenantIds?.Count ?? 0, item.ExpiresUtc, item.Limits
                }).ToArray()
            });
        });

        admin.MapPost("/activation", async Task<IResult> (ActivatePlatformLicenseRequest request, HttpContext context,
            IAntiforgery antiforgery, PlatformLicenseActivationService activation,
            CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context))
                return Results.BadRequest(new { error = "csrf-validation-failed" });
            var userIdText = context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.User.FindFirstValue("sub");
            if (!Guid.TryParse(userIdText, out var actorUserId)) return Results.Unauthorized();
            if (request?.ActivationCode is null || request.ActivationCode.Length > 512 ||
                request.ActivationCode.Any(char.IsControl))
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["activationCode"] = ["Enter an activation code up to 512 characters."]
                });

            var result = await activation.ActivateAsync(request.ActivationCode, actorUserId, cancellationToken);
            if (!result.Succeeded)
            {
                var status = result.ReasonCode == PlatformEntitlementDenialReason.ValidationUnavailable.ToString()
                    ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status422UnprocessableEntity;
                return Results.Problem(statusCode: status,
                    title: status == StatusCodes.Status503ServiceUnavailable
                        ? "Online license activation is unavailable."
                        : "The activation code or returned license is invalid.",
                    extensions: new Dictionary<string, object?> { ["reasonCode"] = result.ReasonCode });
            }

            return Results.Ok(new
            {
                state = "active", result.LicenseId, result.EntitlementIds,
                result.UpdatesThroughUtc, result.AuditRecorded
            });
        }).RequireRateLimiting("auth-recovery");

        return endpoints;
    }
}
