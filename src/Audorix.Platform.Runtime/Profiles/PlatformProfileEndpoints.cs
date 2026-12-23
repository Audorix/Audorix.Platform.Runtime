using System.Text.RegularExpressions;
using Audorix.Platform.Api.Persistence;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Profiles;

public static partial class PlatformProfileEndpoints
{
    public static IEndpointRouteBuilder MapPlatformProfileEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var profile = endpoints.MapGroup("/api/profile").RequireAuthorization().WithTags("Profile");

        profile.MapGet("", async (HttpContext context, UserManager<PlatformUser> users) =>
        {
            var user = await users.GetUserAsync(context.User);
            if (user is null || !user.IsActive) return Results.Unauthorized();
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(ToProfile(user));
        });

        profile.MapPut("", async (ProfileUpdateRequest request, HttpContext context, IAntiforgery antiforgery,
            UserManager<PlatformUser> users, PlatformDbContext db) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            var user = await users.GetUserAsync(context.User);
            if (user is null || !user.IsActive) return Results.Unauthorized();
            var validation = ValidateProfile(request);
            if (validation is not null) return validation;

            await using var transaction = await db.Database.BeginTransactionAsync(context.RequestAborted);
            user.DisplayName = request.DisplayName.Trim();
            user.PreferredLanguage = request.PreferredLanguage.ToLowerInvariant();
            user.TimeZoneId = request.TimeZoneId.Trim();
            user.ThemeMode = request.ThemeMode.ToLowerInvariant();
            user.AvatarUrl = CleanOptional(request.AvatarUrl);
            user.WebsiteUrl = CleanOptional(request.WebsiteUrl);
            user.GitHubUrl = CleanOptional(request.GitHubUrl);
            user.LinkedInUrl = CleanOptional(request.LinkedInUrl);
            var result = await users.UpdateAsync(user);
            if (!result.Succeeded)
            {
                await transaction.RollbackAsync(context.RequestAborted);
                return Results.ValidationProblem(result.Errors.GroupBy(error => error.Code)
                    .ToDictionary(group => group.Key, group => group.Select(error => error.Description).ToArray()));
            }
            AddAudit(db, context, "profile.updated", user.Id.ToString(), new { user.PreferredLanguage, user.ThemeMode });
            await db.SaveChangesAsync(context.RequestAborted);
            await transaction.CommitAsync(context.RequestAborted);
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(ToProfile(user));
        });

        profile.MapPut("/preferences", async (ProfilePreferencesRequest request, HttpContext context,
            IAntiforgery antiforgery, UserManager<PlatformUser> users, PlatformDbContext db) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            var user = await users.GetUserAsync(context.User);
            if (user is null || !user.IsActive) return Results.Unauthorized();
            var language = request.PreferredLanguage?.Trim().ToLowerInvariant();
            var theme = request.ThemeMode?.Trim().ToLowerInvariant();
            var timezone = request.TimeZoneId?.Trim();
            if (language is not ("en" or "es" or "ro")) return Results.ValidationProblem(new Dictionary<string, string[]> { ["preferredLanguage"] = ["Choose en, es or ro."] });
            if (theme is not ("system" or "light" or "dark")) return Results.ValidationProblem(new Dictionary<string, string[]> { ["themeMode"] = ["Choose system, light or dark."] });
            if (!IsTimeZone(timezone)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["timeZoneId"] = ["Choose a valid time zone ID."] });

            await using var transaction = await db.Database.BeginTransactionAsync(context.RequestAborted);
            user.PreferredLanguage = language;
            user.ThemeMode = theme;
            user.TimeZoneId = timezone!;
            var result = await users.UpdateAsync(user);
            if (!result.Succeeded)
            {
                await transaction.RollbackAsync(context.RequestAborted);
                return Results.ValidationProblem(result.Errors.GroupBy(error => error.Code)
                    .ToDictionary(group => group.Key, group => group.Select(error => error.Description).ToArray()));
            }
            AddAudit(db, context, "profile.preferences.updated", user.Id.ToString(), new { user.PreferredLanguage, user.ThemeMode, user.TimeZoneId });
            await db.SaveChangesAsync(context.RequestAborted);
            await transaction.CommitAsync(context.RequestAborted);
            return Results.Ok(new { user.PreferredLanguage, user.ThemeMode, user.TimeZoneId });
        });

        profile.MapPost("/security/password", async (ChangePasswordRequest request, HttpContext context,
            IAntiforgery antiforgery, UserManager<PlatformUser> users, SignInManager<PlatformUser> signIn, PlatformDbContext db) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            var user = await users.GetUserAsync(context.User);
            if (user is null || !user.IsActive) return Results.Unauthorized();
            if (string.IsNullOrWhiteSpace(request.CurrentPassword) || string.IsNullOrWhiteSpace(request.NewPassword))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["password"] = ["Current and new passwords are required."] });

            await using var transaction = await db.Database.BeginTransactionAsync(context.RequestAborted);
            var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
            if (!result.Succeeded)
            {
                await transaction.RollbackAsync(context.RequestAborted);
                return Results.ValidationProblem(result.Errors.GroupBy(error => error.Code)
                    .ToDictionary(group => group.Key, group => group.Select(error => error.Description).ToArray()));
            }
            AddAudit(db, context, "profile.password.changed", user.Id.ToString(), new { });
            await db.SaveChangesAsync(context.RequestAborted);
            await transaction.CommitAsync(context.RequestAborted);
            await signIn.RefreshSignInAsync(user);
            return Results.NoContent();
        });

        return endpoints;
    }

    private static IResult? ValidateProfile(ProfileUpdateRequest request)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.DisplayName) || request.DisplayName.Trim().Length > 160)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["displayName"] = ["Display name is required and must be at most 160 characters."] });
        if (request.PreferredLanguage is not ("en" or "es" or "ro"))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["preferredLanguage"] = ["Choose en, es or ro."] });
        if (!IsTimeZone(request.TimeZoneId))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["timeZoneId"] = ["Choose a valid time zone ID."] });
        if (request.ThemeMode is not ("system" or "light" or "dark"))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["themeMode"] = ["Choose system, light or dark."] });
        foreach (var (field, value) in new[]
                 {
                     ("avatarUrl", request.AvatarUrl), ("websiteUrl", request.WebsiteUrl),
                     ("githubUrl", request.GitHubUrl), ("linkedInUrl", request.LinkedInUrl)
                 })
            if (!IsSafeWebUrl(value)) return Results.ValidationProblem(new Dictionary<string, string[]> { [field] = ["Use an absolute http or https URL without embedded credentials."] });
        return null;
    }

    private static bool IsSafeWebUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        return value.Length <= 500 && Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
               string.IsNullOrEmpty(uri.UserInfo);
    }

    private static bool IsTimeZone(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 100) return false;
        try { _ = TimeZoneInfo.FindSystemTimeZoneById(value); return true; }
        catch (TimeZoneNotFoundException) { return false; }
        catch (InvalidTimeZoneException) { return false; }
    }

    private static string? CleanOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static object ToProfile(PlatformUser user) => new
    {
        user.Id, user.Email, user.DisplayName, user.PreferredLanguage, user.TimeZoneId, user.ThemeMode,
        user.AvatarUrl, user.WebsiteUrl, user.GitHubUrl, user.LinkedInUrl
    };

    private static void AddAudit(PlatformDbContext db, HttpContext context, string action, string targetId, object details)
    {
        var actor = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        db.AccessAuditRecords.Add(new AccessAuditRecord
        {
            Id = Guid.NewGuid(), ActorUserId = Guid.TryParse(actor, out var actorId) ? actorId : null,
            Action = action, TargetType = "user", TargetId = targetId,
            DetailsJson = System.Text.Json.JsonSerializer.Serialize(details), CreatedUtc = DateTimeOffset.UtcNow
        });
    }
}

public sealed record ProfileUpdateRequest(string DisplayName, string PreferredLanguage, string TimeZoneId, string ThemeMode,
    string? AvatarUrl = null, string? WebsiteUrl = null, string? GitHubUrl = null, string? LinkedInUrl = null);
public sealed record ProfilePreferencesRequest(string PreferredLanguage, string TimeZoneId, string ThemeMode);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
