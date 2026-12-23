using System.Security.Cryptography;
using System.Text;
using System.Net.Mail;
using Audorix.Platform.Api.Persistence;
using Audorix.Platform.Api.Modules;
using Audorix.Platform.Api.Settings;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Authorization;

public static class PlatformIdentityEndpoints
{
    public static IEndpointRouteBuilder MapPlatformIdentityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/auth/csrf", (HttpContext context, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(context);
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { requestToken = tokens.RequestToken });
        }).WithTags("Authentication");

        endpoints.MapPost("/api/auth/password/forgot", async (ForgotPasswordRequest request, HttpContext context,
            IAntiforgery antiforgery, UserManager<PlatformUser> users, PlatformEmailService email,
            IConfiguration configuration, IHostEnvironment environment, ILoggerFactory loggerFactory,
            CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            context.Response.Headers.CacheControl = "no-store";
            const string publicMessage = "If an active account matches that address, password reset instructions will be sent.";
            var address = request?.Email?.Trim() ?? string.Empty;
            if (address.Length is < 3 or > 256 || !MailAddress.TryCreate(address, out var parsed) ||
                !string.Equals(parsed.Address, address, StringComparison.OrdinalIgnoreCase))
                return Results.Accepted(value: new { message = publicMessage });
            if (!PlatformPublicUrl.TryGetBaseUri(configuration, environment, out var baseUri))
            {
                loggerFactory.CreateLogger("PlatformPasswordRecovery").LogError("Password recovery public URL is not configured correctly.");
                return Results.Accepted(value: new { message = publicMessage });
            }

            var user = await users.FindByEmailAsync(address);
            if (user is null || !user.IsActive || !user.EmailConfirmed)
                return Results.Accepted(value: new { message = publicMessage });

            try
            {
                var token = await users.GeneratePasswordResetTokenAsync(user);
                var resetUrl = new UriBuilder(baseUri)
                {
                    Fragment = $"reset={Uri.EscapeDataString(user.Email!)}&token={Uri.EscapeDataString(token)}"
                }.Uri;
                var language = user.PreferredLanguage switch { "es" => "es", "ro" => "ro", _ => "en" };
                var subject = language switch
                {
                    "es" => "Restablece tu contrase\u00F1a",
                    "ro" => "Reseteaz\u0103 parola",
                    _ => "Reset your password"
                };
                var body = language switch
                {
                    "es" => $"Recibimos una solicitud para restablecer la contrase\u00F1a de tu cuenta. Abre este enlace para elegir una nueva:\n{resetUrl}\n\nSi no solicitaste el cambio, puedes ignorar este mensaje.",
                    "ro" => $"Am primit o solicitare de resetare a parolei contului t\u0103u. Deschide acest link pentru a alege o parol\u0103 nou\u0103:\n{resetUrl}\n\nDac\u0103 nu ai solicitat schimbarea, po\u021Bi ignora acest mesaj.",
                    _ => $"We received a request to reset your account password. Open this link to choose a new password:\n{resetUrl}\n\nIf you did not request this change, you can ignore this message."
                };
                await email.SendAsync(user.Email!, subject, body, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception exception)
            {
                loggerFactory.CreateLogger("PlatformPasswordRecovery").LogWarning(
                    "Password recovery email could not be sent ({ExceptionType}).", exception.GetType().Name);
            }
            return Results.Accepted(value: new { message = publicMessage });
        }).RequireRateLimiting("auth-recovery").WithTags("Authentication");

        endpoints.MapPost("/api/auth/password/reset", async (ResetPasswordRequest request, HttpContext context,
            IAntiforgery antiforgery, UserManager<PlatformUser> users, SignInManager<PlatformUser> signIn,
            CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            context.Response.Headers.CacheControl = "no-store";
            if (request is null || string.IsNullOrWhiteSpace(request.Email) || request.Email.Length > 256 ||
                string.IsNullOrWhiteSpace(request.Token) || request.Token.Length > 4096 ||
                string.IsNullOrWhiteSpace(request.Password) || request.Password.Length > 256)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["reset"] = ["The reset link or password is invalid or expired."] });
            var user = await users.FindByEmailAsync(request.Email.Trim());
            if (user is null || !user.IsActive || !user.EmailConfirmed)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["reset"] = ["The reset link or password is invalid or expired."] });
            var result = await users.ResetPasswordAsync(user, request.Token, request.Password);
            if (!result.Succeeded)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["reset"] = ["The reset link or password is invalid or expired."] });
            await users.UpdateSecurityStampAsync(user);
            if (context.User.Identity?.IsAuthenticated == true) await signIn.SignOutAsync();
            return Results.Ok(new { reset = true });
        }).RequireRateLimiting("auth-recovery").WithTags("Authentication");

        endpoints.MapPost("/api/auth/login", async (
            LoginRequest request,
            HttpContext context,
            IAntiforgery antiforgery,
            UserManager<PlatformUser> users,
            SignInManager<PlatformUser> signIn,
            PlatformCaptchaService captcha) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!await captcha.ValidateAsync(request.CaptchaToken, context.Connection.RemoteIpAddress?.ToString(), context.RequestAborted))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["captcha"] = ["CAPTCHA verification failed. Please try again."] });
            var user = await users.FindByEmailAsync(request.Email);
            if (user is null || !user.IsActive) return Results.Unauthorized();

            var result = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
            if (!result.Succeeded) return Results.Unauthorized();

            await signIn.SignInAsync(user, isPersistent: request.RememberMe);
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { userId = user.Id, email = user.Email, displayName = user.DisplayName, preferredLanguage = user.PreferredLanguage, timeZoneId = user.TimeZoneId, themeMode = user.ThemeMode });
        }).WithTags("Authentication");

        endpoints.MapGet("/api/auth/me", async (HttpContext context, UserManager<PlatformUser> users, PlatformTenantContext tenantContext,
            IAccessControlSnapshotStore snapshots, AccessControlEvaluator evaluator) =>
        {
            if (context.User.Identity?.IsAuthenticated != true) return Results.Unauthorized();
            var user = await users.GetUserAsync(context.User);
            if (user is null || !user.IsActive) return Results.Unauthorized();
            var snapshot = await snapshots.ReadForUserAsync(user.Id.ToString(), context.RequestAborted);
            var tenantId = await tenantContext.ResolveAsync(context, user.Id, context.RequestAborted);
            context.Response.Headers.CacheControl = "no-store";
            var canManageAccess = evaluator.Evaluate(snapshot, new AccessRequest(user.Id.ToString(), "platform.access.manage")).Allowed;
            var canManageSettings = evaluator.Evaluate(snapshot, new AccessRequest(user.Id.ToString(), "platform.settings.manage")).Allowed;
            var canManageLicense = evaluator.Evaluate(snapshot, new AccessRequest(user.Id.ToString(), "platform.license.manage")).Allowed;
            var canManageFeatures = evaluator.Evaluate(snapshot, new AccessRequest(user.Id.ToString(), "platform.features.manage")).Allowed;
            var canManageWork = evaluator.Evaluate(snapshot, new AccessRequest(user.Id.ToString(), "platform.work.manage")).Allowed;
            var canManageStorage = evaluator.Evaluate(snapshot, new AccessRequest(user.Id.ToString(), "platform.storage.manage")).Allowed;
            var canViewAudit = evaluator.Evaluate(snapshot, new AccessRequest(user.Id.ToString(), "platform.audit.view")).Allowed;
            var canViewNotifications = evaluator.Evaluate(snapshot, new AccessRequest(user.Id.ToString(), "platform.notifications.view")).Allowed;
            var tenantScope = tenantId?.ToString();
            var canViewSupport = evaluator.Evaluate(snapshot, new AccessRequest(user.Id.ToString(), "support.conversations.view", tenantScope)).Allowed ||
                                 evaluator.Evaluate(snapshot, new AccessRequest(user.Id.ToString(), "support.conversations.manage", tenantScope)).Allowed;
            var canManageSupport = evaluator.Evaluate(snapshot, new AccessRequest(user.Id.ToString(), "support.conversations.manage", tenantScope)).Allowed;
            return Results.Ok(new { userId = user.Id, email = user.Email, displayName = user.DisplayName, preferredLanguage = user.PreferredLanguage,
                timeZoneId = user.TimeZoneId, themeMode = user.ThemeMode, canManageAccess, canManageSettings, canManageLicense, canManageFeatures, canManageWork, canManageStorage,
                canViewAudit, canViewNotifications, canViewSupport, canManageSupport });
        }).RequireAuthorization().WithTags("Authentication");

        endpoints.MapPost("/api/auth/logout", async (HttpContext context, IAntiforgery antiforgery, SignInManager<PlatformUser> signIn) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            await signIn.SignOutAsync();
            return Results.NoContent();
        }).RequireAuthorization().WithTags("Authentication");

        endpoints.MapPost("/api/setup/bootstrap", BootstrapFirstAdministrator)
            .RequireRateLimiting("setup-bootstrap").WithTags("Setup");
        endpoints.MapGet("/api/setup/status", async (HttpContext context, PlatformDbContext db, IConfiguration configuration,
            PlatformEmailService email, CancellationToken cancellationToken) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var databaseReady = await db.Database.CanConnectAsync(cancellationToken);
            var state = await db.PlatformSetupStates.AsNoTracking().SingleOrDefaultAsync(item => item.Id == 1, cancellationToken);
            var setupComplete = state?.IsComplete == true || await db.Users.AsNoTracking().AnyAsync(cancellationToken);
            return Results.Ok(new
            {
                setupComplete,
                databaseReady,
                databaseProvider = configuration["Platform:Database:Provider"] ?? (configuration.GetConnectionString("PlatformDatabase") is null ? "SQLite" : "PostgreSQL"),
                emailConfigured = await email.HasEffectiveConfigurationAsync(cancellationToken)
            });
        }).AllowAnonymous().WithTags("Setup");
        endpoints.MapPlatformExternalAuthenticationEndpoints();
        return endpoints;
    }

    private static async Task<IResult> BootstrapFirstAdministrator(
        BootstrapAdministratorRequest request,
        HttpContext context,
        IConfiguration configuration,
        PlatformDbContext db,
        UserManager<PlatformUser> users,
        RoleManager<PlatformRole> roles,
        PermissionCatalog permissions)
    {
        var expectedToken = configuration["Platform:Bootstrap:Token"];
        var suppliedToken = context.Request.Headers["X-Setup-Token"].ToString();
        if (string.IsNullOrWhiteSpace(expectedToken) || expectedToken.Length < 32 || !SecureEquals(expectedToken, suppliedToken))
            return Results.Unauthorized();

        if (request is null || string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["credentials"] = ["Email and password are required."] });

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, context.RequestAborted);
        var existingState = await db.PlatformSetupStates.SingleOrDefaultAsync(state => state.Id == 1, context.RequestAborted);
        if (existingState?.IsComplete == true || await users.Users.AnyAsync(context.RequestAborted))
        {
            await transaction.RollbackAsync(context.RequestAborted);
            return Results.Conflict(new { error = "setup-already-completed" });
        }
        var user = new PlatformUser
        {
            Id = Guid.NewGuid(),
            UserName = request.Email.Trim(),
            Email = request.Email.Trim(),
            EmailConfirmed = true,
            IsActive = true,
            DisplayName = string.IsNullOrWhiteSpace(request.DisplayName) ? request.Email.Trim() : request.DisplayName.Trim()
        };
        var createResult = await users.CreateAsync(user, request.Password);
        if (!createResult.Succeeded)
        {
            await transaction.RollbackAsync(context.RequestAborted);
            return Results.ValidationProblem(createResult.Errors.GroupBy(error => error.Code)
                .ToDictionary(group => group.Key, group => group.Select(error => error.Description).ToArray()));
        }

        const string roleName = "Platform Administrator";
        var role = new PlatformRole { Id = Guid.NewGuid(), Name = roleName, IsProtected = true };
        var roleResult = await roles.CreateAsync(role);
        if (!roleResult.Succeeded)
        {
            await transaction.RollbackAsync(context.RequestAborted);
            return Results.Problem("Could not create the protected administrator role.", statusCode: StatusCodes.Status500InternalServerError);
        }

        var group = new AccessGroupEntity
        {
            Id = Guid.NewGuid(),
            Key = "platform-administrators",
            Name = "Platform Administrators",
            IsProtected = true
        };
        db.AccessGroups.Add(group);
        db.GroupMemberships.Add(new GroupMembershipEntity { GroupId = group.Id, UserId = user.Id });
        db.GroupRoleAssignments.Add(new GroupRoleAssignmentEntity
        {
            Id = Guid.NewGuid(), GroupId = group.Id, RoleId = role.Id, AssignmentScopeKey = "platform"
        });
        db.RolePermissionGrants.AddRange(permissions.Permissions.Select(permission => new RolePermissionGrantEntity
        {
            Id = Guid.NewGuid(),
            RoleId = role.Id,
            PermissionKey = permission.Key,
            Effect = (int)PermissionEffect.Allow,
            ScopeKind = (int)PermissionScopeKind.Platform,
            ScopeKey = "platform"
        }));
        db.AccessAuditRecords.Add(new AccessAuditRecord
        {
            Id = Guid.NewGuid(), ActorUserId = user.Id, Action = "setup.bootstrap.completed",
            TargetType = "user", TargetId = user.Id.ToString(), DetailsJson = "{}"
        });
        db.PlatformSetupStates.Add(new PlatformSetupStateEntity
        {
            Id = 1, IsComplete = true, CompletedUtc = DateTimeOffset.UtcNow, FirstAdministratorUserId = user.Id
        });

        try
        {
            await db.SaveChangesAsync(context.RequestAborted);
            await transaction.CommitAsync(context.RequestAborted);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(context.RequestAborted);
            return Results.Conflict(new { error = "setup-bootstrap-conflict" });
        }

        return Results.Created("/api/auth/me", new { userId = user.Id, email = user.Email });
    }

    private static bool SecureEquals(string expected, string supplied)
    {
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var suppliedBytes = Encoding.UTF8.GetBytes(supplied);
        return expectedBytes.Length == suppliedBytes.Length && CryptographicOperations.FixedTimeEquals(expectedBytes, suppliedBytes);
    }
}

public sealed record LoginRequest(string Email, string Password, bool RememberMe = false, string? CaptchaToken = null);
public sealed record BootstrapAdministratorRequest(string Email, string Password, string? DisplayName = null);
public sealed record ForgotPasswordRequest(string Email);
public sealed record ResetPasswordRequest(string Email, string Token, string Password);
