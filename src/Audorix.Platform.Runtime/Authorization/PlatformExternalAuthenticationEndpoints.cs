using Audorix.Platform.Api.Persistence;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Authorization;

public static class PlatformExternalAuthenticationEndpoints
{
    public static IEndpointRouteBuilder MapPlatformExternalAuthenticationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var external = endpoints.MapGroup("/api/auth/external");

        external.MapGet("/providers", async (Guid? tenantId, ExternalAuthenticationCatalog catalog,
            PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            var providers = catalog.Providers.AsEnumerable();
            if (tenantId is not null)
            {
                if (!await db.PlatformTenants.AsNoTracking().AnyAsync(item => item.Id == tenantId && item.IsActive, cancellationToken))
                    return Results.Ok(new { providers = Array.Empty<object>() });
                var enabledIds = await db.PlatformTenantAuthProviders.AsNoTracking()
                    .Where(item => item.TenantId == tenantId && item.IsEnabled)
                    .Select(item => item.ProviderId).ToArrayAsync(cancellationToken);
                providers = providers.Where(provider => enabledIds.Contains(provider.Id, StringComparer.OrdinalIgnoreCase));
            }
            return Results.Ok(new { providers = providers.Select(provider => new { id = provider.Id, displayName = provider.DisplayName }) });
        }).AllowAnonymous().WithTags("Authentication");

        external.MapGet("/linked", async (UserManager<PlatformUser> users, ExternalAuthenticationCatalog catalog, HttpContext context) =>
        {
            var user = await users.GetUserAsync(context.User);
            if (user is null || !user.IsActive) return Results.Unauthorized();
            var logins = await users.GetLoginsAsync(user);
            return Results.Ok(new
            {
                providers = logins.Select(login => new
                {
                    id = catalog.TryGetByScheme(login.LoginProvider, out var provider) ? provider.Id : login.LoginProvider,
                    displayName = catalog.TryGetByScheme(login.LoginProvider, out provider) ? provider.DisplayName : login.LoginProvider
                })
            });
        }).RequireAuthorization().WithTags("Authentication");

        external.MapGet("/{providerId}/challenge", async (string providerId, string? returnUrl, Guid? tenantId,
            ExternalAuthenticationCatalog catalog, SignInManager<PlatformUser> signIn, PlatformDbContext db,
            CancellationToken cancellationToken) =>
        {
            if (!catalog.TryGetById(providerId, out var provider)) return Results.NotFound();
            if (tenantId is not null && !await db.PlatformTenants.AsNoTracking().AnyAsync(item => item.Id == tenantId && item.IsActive, cancellationToken))
                return Results.NotFound();
            if (tenantId is not null && !await db.PlatformTenantAuthProviders.AsNoTracking()
                    .AnyAsync(item => item.TenantId == tenantId && item.ProviderId == provider.Id && item.IsEnabled, cancellationToken))
                return Results.NotFound();
            var safeReturnUrl = GetSafeReturnUrl(returnUrl);
            if (safeReturnUrl is null) return Results.BadRequest(new { error = "invalid-return-url" });
            var callback = BuildCallbackUrl(safeReturnUrl, linkFlow: false, tenantId: tenantId);
            var properties = signIn.ConfigureExternalAuthenticationProperties(provider.Scheme, callback);
            return Results.Challenge(properties, [provider.Scheme]);
        }).AllowAnonymous().WithTags("Authentication");

        external.MapPost("/{providerId}/link", async (string providerId, HttpContext context, IAntiforgery antiforgery,
            ExternalAuthenticationCatalog catalog, UserManager<PlatformUser> users, SignInManager<PlatformUser> signIn) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            var user = await users.GetUserAsync(context.User);
            if (user is null || !user.IsActive) return Results.Unauthorized();
            if (!catalog.TryGetById(providerId, out var provider)) return Results.NotFound();

            var callback = BuildCallbackUrl("/?view=profile", linkFlow: true, user.Id);
            var properties = signIn.ConfigureExternalAuthenticationProperties(provider.Scheme, callback, user.Id.ToString());
            return Results.Challenge(properties, [provider.Scheme]);
        }).RequireAuthorization().WithTags("Authentication");

        external.MapDelete("/linked/{providerId}", async (string providerId, HttpContext context, IAntiforgery antiforgery,
            ExternalAuthenticationCatalog catalog, UserManager<PlatformUser> users) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            var user = await users.GetUserAsync(context.User);
            if (user is null || !user.IsActive) return Results.Unauthorized();
            if (!catalog.TryGetById(providerId, out var provider)) return Results.NotFound();

            var login = (await users.GetLoginsAsync(user)).FirstOrDefault(item => item.LoginProvider == provider.Scheme);
            if (login is null) return Results.NotFound();
            var remainingLogins = await users.GetLoginsAsync(user);
            if (remainingLogins.Count <= 1 && !await users.HasPasswordAsync(user))
                return Results.Conflict(new { error = "cannot-remove-last-sign-in-method" });

            var result = await users.RemoveLoginAsync(user, login.LoginProvider, login.ProviderKey);
            return result.Succeeded ? Results.NoContent() : Results.Problem(statusCode: StatusCodes.Status409Conflict,
                title: "The external sign-in method could not be removed.");
        }).RequireAuthorization().WithTags("Authentication");

        external.MapGet("/callback", CompleteExternalSignIn).AllowAnonymous().WithTags("Authentication");
        return endpoints;
    }

    private static async Task<IResult> CompleteExternalSignIn(HttpContext context,
        UserManager<PlatformUser> users, SignInManager<PlatformUser> signIn,
        PlatformDbContext db, ExternalAuthenticationCatalog catalog, CancellationToken cancellationToken)
    {
        var returnUrl = GetSafeReturnUrl(context.Request.Query["returnUrl"]);
        if (returnUrl is null) return Results.BadRequest(new { error = "invalid-return-url" });

        var isLinkFlow = string.Equals(context.Request.Query["flow"], "link", StringComparison.Ordinal);
        if (isLinkFlow)
        {
            var userId = context.Request.Query["userId"].ToString();
            if (!Guid.TryParse(userId, out _)) return Results.BadRequest(new { error = "invalid-link-flow" });
            var currentUser = await users.FindByIdAsync(userId);
            if (currentUser is null || !currentUser.IsActive) return Results.Unauthorized();
            var loginInfo = await signIn.GetExternalLoginInfoAsync(userId);
            if (loginInfo is null) return Results.Redirect(AddResult(returnUrl, "authError", "external-link-failed"));

            var existingLogins = await users.GetLoginsAsync(currentUser);
            if (existingLogins.Any(item => item.LoginProvider == loginInfo.LoginProvider))
            {
                await context.SignOutAsync(IdentityConstants.ExternalScheme);
                return Results.Redirect(AddResult(returnUrl, "authError", "external-provider-already-linked"));
            }

            var result = await users.AddLoginAsync(currentUser, loginInfo);
            await context.SignOutAsync(IdentityConstants.ExternalScheme);
            if (!result.Succeeded)
            {
                var error = result.Errors.Any(item => item.Code.Contains("LoginAlreadyAssociated", StringComparison.OrdinalIgnoreCase))
                    ? "external-account-already-linked"
                    : "external-link-failed";
                return Results.Redirect(AddResult(returnUrl, "authError", error));
            }
            return Results.Redirect(AddResult(returnUrl, "externalAuth", "linked"));
        }

        var externalInfo = await signIn.GetExternalLoginInfoAsync();
        if (externalInfo is null)
            return Results.Redirect(AddResult(returnUrl, "authError", "external-sign-in-failed"));

        var user = await users.FindByLoginAsync(externalInfo.LoginProvider, externalInfo.ProviderKey);
        await context.SignOutAsync(IdentityConstants.ExternalScheme);
        if (user is null)
            return Results.Redirect(AddResult(returnUrl, "authError", "external-account-not-linked"));
        if (!user.IsActive)
            return Results.Redirect(AddResult(returnUrl, "authError", "account-disabled"));

        var tenantIdRaw = context.Request.Query["tenantId"].ToString();
        if (!string.IsNullOrWhiteSpace(tenantIdRaw))
        {
            if (!Guid.TryParse(tenantIdRaw, out var tenantId) ||
                !catalog.TryGetByScheme(externalInfo.LoginProvider, out var provider))
                return Results.Redirect(AddResult(returnUrl, "authError", "tenant-sso-not-available"));
            var tenantIsActive = await db.PlatformTenants.AsNoTracking()
                .AnyAsync(item => item.Id == tenantId && item.IsActive, cancellationToken);
            var providerIsEnabled = tenantIsActive && await db.PlatformTenantAuthProviders.AsNoTracking().AnyAsync(item =>
                item.TenantId == tenantId && item.ProviderId == provider.Id && item.IsEnabled, cancellationToken);
            if (!providerIsEnabled) return Results.Redirect(AddResult(returnUrl, "authError", "tenant-sso-not-available"));
            var isMember = await db.PlatformTenantMemberships.AsNoTracking().AnyAsync(item =>
                item.TenantId == tenantId && item.UserId == user.Id && item.IsActive, cancellationToken);
            if (!isMember) return Results.Redirect(AddResult(returnUrl, "authError", "tenant-membership-required"));
        }

        await signIn.SignInAsync(user, isPersistent: false, authenticationMethod: externalInfo.LoginProvider);
        return Results.Redirect(returnUrl);
    }

    private static string? GetSafeReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(returnUrl)) return "/";
        if (!returnUrl.StartsWith('/') || returnUrl.StartsWith("//", StringComparison.Ordinal) ||
            returnUrl.Contains('\\') || Uri.TryCreate(returnUrl, UriKind.Absolute, out _))
            return null;
        return returnUrl;
    }

    private static string BuildCallbackUrl(string returnUrl, bool linkFlow, Guid? userId = null, Guid? tenantId = null)
    {
        var callback = $"/api/auth/external/callback?returnUrl={Uri.EscapeDataString(returnUrl)}";
        if (tenantId is not null) callback += $"&tenantId={tenantId.Value:D}";
        if (!linkFlow) return callback;
        if (userId is null) throw new ArgumentNullException(nameof(userId));
        return callback + $"&flow=link&userId={userId.Value:D}";
    }

    private static string AddResult(string returnUrl, string key, string value)
    {
        var separator = returnUrl.Contains('?') ? "&" : "?";
        return $"{returnUrl}{separator}{Uri.EscapeDataString(key)}={Uri.EscapeDataString(value)}";
    }
}
