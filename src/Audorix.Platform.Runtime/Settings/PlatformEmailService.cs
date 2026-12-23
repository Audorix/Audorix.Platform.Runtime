using System.Net.Mail;
using System.Text.Json;
using Audorix.Platform.Api.Persistence;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Settings;

public sealed record PlatformSmtpSettings(string Host, int Port, string FromName, string FromAddress,
    string Username, string Password, bool EnableSsl, int TimeoutSeconds = 20);

public sealed record UpdatePlatformSmtpSettingsRequest(string Host, int Port, string FromName,
    string FromAddress, string Username, string? Password, bool EnableSsl, bool ClearPassword = false);

internal sealed record StoredPlatformSmtpSettings(string Host, int Port, string FromName,
    string FromAddress, string Username, string ProtectedPassword, bool EnableSsl);

public sealed class PlatformEmailService(PlatformDbContext db, IConfiguration configuration, IDataProtectionProvider protection)
{
    private const string SettingKey = "providers.email.smtp";
    private const string ProtectorPurpose = "Audorix.Platform.Email.Smtp.Password.v1";
    private readonly IDataProtector _protector = protection.CreateProtector(ProtectorPurpose);
    private static readonly string[] ConfigKeys =
    [
        "Platform:Email:Smtp:Host", "Platform:Email:Smtp:Port", "Platform:Email:Smtp:FromName",
        "Platform:Email:Smtp:FromAddress", "Platform:Email:Smtp:Username", "Platform:Email:Smtp:Password",
        "Platform:Email:Smtp:EnableSsl"
    ];

    public async Task<(PlatformSmtpSettings? Settings, bool HasPassword, bool IsHostManaged)> GetEffectiveAsync(CancellationToken cancellationToken)
    {
        var stored = await ReadStoredAsync(cancellationToken);
        var host = configuration[ConfigKeys[0]] ?? stored?.Host;
        var portText = configuration[ConfigKeys[1]];
        var port = int.TryParse(portText, out var configuredPort) ? configuredPort : stored?.Port ?? 587;
        var fromName = configuration[ConfigKeys[2]] ?? stored?.FromName ?? string.Empty;
        var fromAddress = configuration[ConfigKeys[3]] ?? stored?.FromAddress;
        var username = configuration[ConfigKeys[4]] ?? stored?.Username ?? string.Empty;
        var configuredPassword = configuration[ConfigKeys[5]];
        var password = configuredPassword ?? (string.IsNullOrEmpty(stored?.ProtectedPassword) ? string.Empty : _protector.Unprotect(stored.ProtectedPassword));
        var sslText = configuration[ConfigKeys[6]];
        var enableSsl = bool.TryParse(sslText, out var configuredSsl) ? configuredSsl : stored?.EnableSsl ?? true;
        var hasPassword = !string.IsNullOrEmpty(password);
        var isHostManaged = ConfigKeys.Any(key => configuration[key] is not null);
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(fromAddress))
            return (null, hasPassword, isHostManaged);
        return (new PlatformSmtpSettings(host, port, fromName, fromAddress, username, password, enableSsl), hasPassword, isHostManaged);
    }

    public async Task<bool> HasEffectiveConfigurationAsync(CancellationToken cancellationToken)
    {
        var stored = await ReadStoredAsync(cancellationToken);
        var host = configuration[ConfigKeys[0]] ?? stored?.Host;
        var fromAddress = configuration[ConfigKeys[3]] ?? stored?.FromAddress;
        return !string.IsNullOrWhiteSpace(host) && !string.IsNullOrWhiteSpace(fromAddress);
    }

    internal async Task<(StoredPlatformSmtpSettings? Settings, bool IsHostManaged)> GetAdminAsync(CancellationToken cancellationToken)
    {
        var stored = await ReadStoredAsync(cancellationToken);
        var effective = await GetEffectiveAsync(cancellationToken);
        return (stored, effective.IsHostManaged);
    }

    public async Task SaveAsync(UpdatePlatformSmtpSettingsRequest request, Guid actorId, CancellationToken cancellationToken)
    {
        var existing = await ReadStoredAsync(cancellationToken);
        var protectedPassword = existing?.ProtectedPassword ?? string.Empty;
        if (request.ClearPassword) protectedPassword = string.Empty;
        else if (!string.IsNullOrWhiteSpace(request.Password)) protectedPassword = _protector.Protect(request.Password);

        var stored = new StoredPlatformSmtpSettings(request.Host.Trim(), request.Port, request.FromName.Trim(),
            request.FromAddress.Trim(), request.Username.Trim(), protectedPassword, request.EnableSsl);
        var row = await db.PlatformSettings.SingleOrDefaultAsync(item => item.Key == SettingKey, cancellationToken);
        if (row is null)
        {
            row = new PlatformSettingEntity { Key = SettingKey };
            db.PlatformSettings.Add(row);
        }
        row.ValueJson = JsonSerializer.Serialize(stored);
        row.ChangedUtc = DateTimeOffset.UtcNow;
        row.ChangedByUserId = actorId;
        db.AccessAuditRecords.Add(new AccessAuditRecord
        {
            Id = Guid.NewGuid(), ActorUserId = actorId, Action = "platform.provider.email.smtp.updated",
            TargetType = "provider", TargetId = "email.smtp",
            DetailsJson = JsonSerializer.Serialize(new { request.Host, request.Port, request.FromAddress, request.EnableSsl }),
            CreatedUtc = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken)
    {
        var (settings, _, _) = await GetEffectiveAsync(cancellationToken);
        if (settings is null) throw new InvalidOperationException("SMTP is not configured.");
        using var message = new MailMessage
        {
            From = new MailAddress(settings.FromAddress, settings.FromName),
            Subject = subject,
            Body = body,
            IsBodyHtml = false
        };
        message.To.Add(new MailAddress(recipient));
        using var client = new SmtpClient(settings.Host, settings.Port)
        {
            EnableSsl = settings.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = Math.Clamp(settings.TimeoutSeconds, 5, 120)
        };
        if (!string.IsNullOrWhiteSpace(settings.Username))
            client.Credentials = new System.Net.NetworkCredential(settings.Username, settings.Password);
        await client.SendMailAsync(message, cancellationToken);
    }

    private async Task<StoredPlatformSmtpSettings?> ReadStoredAsync(CancellationToken cancellationToken)
    {
        var row = await db.PlatformSettings.AsNoTracking().SingleOrDefaultAsync(item => item.Key == SettingKey, cancellationToken);
        return row is null ? null : JsonSerializer.Deserialize<StoredPlatformSmtpSettings>(row.ValueJson);
    }
}

public static class PlatformEmailEndpoints
{
    public static IEndpointRouteBuilder MapPlatformEmailEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var admin = endpoints.MapGroup("/api/platform/providers/email/smtp")
            .RequireAuthorization("platform.settings.manage").WithTags("Providers");
        admin.MapGet("", async (PlatformEmailService email, CancellationToken cancellationToken) =>
        {
            var (stored, locked) = await email.GetAdminAsync(cancellationToken);
            var (effective, hasPassword, _) = await email.GetEffectiveAsync(cancellationToken);
            return Results.Ok(new
            {
                host = effective?.Host ?? stored?.Host ?? string.Empty,
                port = effective?.Port ?? stored?.Port ?? 587,
                fromName = effective?.FromName ?? stored?.FromName ?? string.Empty,
                fromAddress = effective?.FromAddress ?? stored?.FromAddress ?? string.Empty,
                username = effective?.Username ?? stored?.Username ?? string.Empty,
                enableSsl = effective?.EnableSsl ?? stored?.EnableSsl ?? true,
                hasPassword,
                isHostManaged = locked
            });
        });

        admin.MapPut("", async (UpdatePlatformSmtpSettingsRequest request, HttpContext context, IAntiforgery antiforgery,
            IConfiguration configuration, PlatformEmailService email) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (ConfigKeysArePresent(configuration)) return Results.Conflict(new { error = "smtp-controlled-by-deployment" });
            var errors = new Dictionary<string, string[]>();
            if (string.IsNullOrWhiteSpace(request.Host) || request.Host.Length > 253) errors["host"] = ["Enter an SMTP host."];
            if (request.Port is < 1 or > 65535) errors["port"] = ["Port must be between 1 and 65535."];
            if (!MailAddress.TryCreate(request.FromAddress, out var from) || !string.Equals(from.Address, request.FromAddress.Trim(), StringComparison.OrdinalIgnoreCase)) errors["fromAddress"] = ["Enter a valid sender email address."];
            if (request.FromName?.Length > 160) errors["fromName"] = ["Sender name must be 160 characters or fewer."];
            if (request.Username?.Length > 200 || request.Password?.Length > 2000) errors["username"] = ["SMTP credentials exceed the supported length."];
            if (!string.IsNullOrWhiteSpace(request.Username) && string.IsNullOrWhiteSpace(request.Password) && !request.ClearPassword)
            {
                var (stored, _) = await email.GetAdminAsync(context.RequestAborted);
                if (string.IsNullOrEmpty(stored?.ProtectedPassword)) errors["password"] = ["Provide the SMTP password or configure a relay that does not require authentication."];
            }
            if (errors.Count > 0) return Results.ValidationProblem(errors);
            var actor = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (!Guid.TryParse(actor, out var actorId)) return Results.Unauthorized();
            await email.SaveAsync(request, actorId, context.RequestAborted);
            return Results.Ok(new { saved = true });
        });

        admin.MapPost("/test", async (TestPlatformEmailRequest request, HttpContext context, IAntiforgery antiforgery,
            PlatformEmailService email, ILoggerFactory loggerFactory) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!MailAddress.TryCreate(request.Recipient, out var recipient) || !string.Equals(recipient.Address, request.Recipient.Trim(), StringComparison.OrdinalIgnoreCase))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["recipient"] = ["Enter a valid recipient email address."] });
            try
            {
                await email.SendAsync(recipient.Address, "SMTP configuration test", "This message confirms that outbound email is configured for your platform.", context.RequestAborted);
                return Results.Ok(new { sent = true });
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                loggerFactory.CreateLogger("PlatformEmail").LogWarning("SMTP test message failed ({ExceptionType}).", exception.GetType().Name);
                return Results.Problem(statusCode: StatusCodes.Status502BadGateway, title: "SMTP test message could not be sent.");
            }
        });
        return endpoints;
    }

    private static bool ConfigKeysArePresent(IConfiguration configuration) => new[]
    {
        "Platform:Email:Smtp:Host", "Platform:Email:Smtp:Port", "Platform:Email:Smtp:FromName",
        "Platform:Email:Smtp:FromAddress", "Platform:Email:Smtp:Username", "Platform:Email:Smtp:Password",
        "Platform:Email:Smtp:EnableSsl"
    }.Any(key => configuration[key] is not null);
}

public sealed record TestPlatformEmailRequest(string Recipient);
