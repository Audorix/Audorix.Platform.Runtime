using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Text.Json;
using System.Data;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration.CommandLine;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Audorix.Platform.Api.Modules;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace Audorix.Platform.Api.Settings;

public sealed record PlatformAiCompletion(string Text, string Provider, string Model, int InputTokens, int OutputTokens);

public interface IPlatformAiProvider
{
    string ProviderId { get; }
    bool IsConfigured { get; }
    string Model { get; }
    Task<PlatformAiCompletion> CompleteAsync(string systemPrompt, string userPrompt, int maxOutputTokens, CancellationToken cancellationToken);
}

public sealed class AnthropicPlatformAiProvider(HttpClient httpClient, IConfiguration configuration) : IPlatformAiProvider
{
    public string ProviderId => "anthropic";
    public string Model => configuration["Platform:AI:Anthropic:Model"] ?? string.Empty;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(configuration["Platform:AI:Anthropic:ApiKey"]) && !string.IsNullOrWhiteSpace(Model);

    public async Task<PlatformAiCompletion> CompleteAsync(string systemPrompt, string userPrompt, int maxOutputTokens, CancellationToken cancellationToken)
    {
        var key = configuration["Platform:AI:Anthropic:ApiKey"];
        if (!IsConfigured || string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Anthropic AI provider is not configured.");

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
        request.Headers.Add("x-api-key", key);
        request.Headers.Add("anthropic-version", "2023-06-01");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Content = JsonContent.Create(new AnthropicRequest(Model, Math.Clamp(maxOutputTokens, 1, 1024), systemPrompt,
            [new AnthropicMessage("user", userPrompt)]));
        using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new PlatformAiProviderException("The configured AI provider returned an unsuccessful response.");
        var payload = await response.Content.ReadFromJsonAsync<AnthropicResponse>(cancellationToken: cancellationToken)
            ?? throw new PlatformAiProviderException("The configured AI provider returned an invalid response.");
        var text = string.Join("\n", payload.Content.Where(item => item.Type == "text").Select(item => item.Text).Where(value => !string.IsNullOrWhiteSpace(value)));
        if (string.IsNullOrWhiteSpace(text)) throw new PlatformAiProviderException("The configured AI provider returned no text content.");
        return new PlatformAiCompletion(text, ProviderId, payload.Model ?? Model, payload.Usage?.InputTokens ?? 0, payload.Usage?.OutputTokens ?? 0);
    }

    private sealed record AnthropicRequest(string Model, int MaxTokens, string System, IReadOnlyList<AnthropicMessage> Messages);
    private sealed record AnthropicMessage(string Role, string Content);
    private sealed record AnthropicResponse(string? Model, IReadOnlyList<AnthropicContent> Content, AnthropicUsage? Usage);
    private sealed record AnthropicContent(string Type, string? Text);
    private sealed record AnthropicUsage([property: JsonPropertyName("input_tokens")] int InputTokens,
        [property: JsonPropertyName("output_tokens")] int OutputTokens);
}

public sealed class OpenAiPlatformProvider(HttpClient httpClient, IConfiguration configuration) : IPlatformAiProvider
{
    public string ProviderId => "openai";
    public string Model => configuration["Platform:AI:OpenAI:Model"] ?? string.Empty;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(configuration["Platform:AI:OpenAI:ApiKey"]) && !string.IsNullOrWhiteSpace(Model);

    public async Task<PlatformAiCompletion> CompleteAsync(string systemPrompt, string userPrompt, int maxOutputTokens, CancellationToken cancellationToken)
    {
        var key = configuration["Platform:AI:OpenAI:ApiKey"];
        if (!IsConfigured || string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("OpenAI provider is not configured.");
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/responses");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Content = JsonContent.Create(new OpenAiRequest(Model, systemPrompt, userPrompt, Math.Clamp(maxOutputTokens, 1, 1024)));
        using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode) throw new PlatformAiProviderException("The configured AI provider returned an unsuccessful response.");
        var payload = await response.Content.ReadFromJsonAsync<OpenAiResponse>(cancellationToken: cancellationToken)
            ?? throw new PlatformAiProviderException("The configured AI provider returned an invalid response.");
        var text = string.Join("\n", payload.Output.SelectMany(item => item.Content ?? [])
            .Where(item => item.Type == "output_text").Select(item => item.Text).Where(value => !string.IsNullOrWhiteSpace(value)));
        if (string.IsNullOrWhiteSpace(text)) throw new PlatformAiProviderException("The configured AI provider returned no text content.");
        return new PlatformAiCompletion(text, ProviderId, payload.Model ?? Model, payload.Usage?.InputTokens ?? 0, payload.Usage?.OutputTokens ?? 0);
    }

    private sealed record OpenAiRequest(string Model, string Instructions, string Input,
        [property: JsonPropertyName("max_output_tokens")] int MaxOutputTokens);
    private sealed record OpenAiResponse(string? Model, IReadOnlyList<OpenAiOutput> Output, OpenAiUsage? Usage);
    private sealed record OpenAiOutput(IReadOnlyList<OpenAiContent>? Content);
    private sealed record OpenAiContent(string Type, string? Text);
    private sealed record OpenAiUsage([property: JsonPropertyName("input_tokens")] int InputTokens,
        [property: JsonPropertyName("output_tokens")] int OutputTokens);
}

public sealed class PlatformAiProviderException(string message) : Exception(message);

public sealed class PlatformAiProviderRouter(IConfiguration configuration, IEnumerable<IPlatformAiProvider> providers)
{
    public string SelectedProvider => configuration["Platform:AI:Provider"] ?? string.Empty;
    public IReadOnlyList<string> FallbackProviders => (configuration["Platform:AI:FallbackProviders"] ?? string.Empty)
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    public IPlatformAiProvider? Selected => providers.FirstOrDefault(provider => provider.ProviderId.Equals(SelectedProvider, StringComparison.OrdinalIgnoreCase));
    public IReadOnlyList<IPlatformAiProvider> Candidates => new[] { SelectedProvider }.Concat(FallbackProviders)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Select(id => providers.FirstOrDefault(provider => provider.ProviderId.Equals(id, StringComparison.OrdinalIgnoreCase)))
        .Where(provider => provider?.IsConfigured == true).Select(provider => provider!).ToArray();
    public bool IsConfigured => Selected?.IsConfigured == true;

    public async Task<PlatformAiCompletion> CompleteWithFallbackAsync(string systemPrompt, string userPrompt, int maxOutputTokens, CancellationToken cancellationToken)
    {
        var candidates = Candidates;
        if (candidates.Count == 0) throw new PlatformAiProviderException("No configured AI provider is available.");
        foreach (var provider in candidates)
        {
            try { return await provider.CompleteAsync(systemPrompt, userPrompt, maxOutputTokens, cancellationToken); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException) { }
        }
        throw new PlatformAiProviderException("All configured AI providers failed.");
    }
}

public sealed class PlatformAiUsageService(PlatformAiProviderRouter router, Audorix.Platform.Api.Persistence.PlatformDbContext db,
    IConfiguration configuration)
{
    public async Task<PlatformAiCompletion> CompleteAndRecordAsync(Guid userId, Guid? tenantId, string purpose,
        string systemPrompt, string userPrompt, int maxOutputTokens, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(purpose) || purpose.Length > 80)
            throw new ArgumentException("AI usage purpose must contain between 1 and 80 characters.", nameof(purpose));
        var outputLimit = await ReadLimitAsync("Platform:AI:Limits:MaxOutputTokens", "ai.limits.maxOutputTokens", 1024, 1, 8192, cancellationToken);
        maxOutputTokens = Math.Clamp(maxOutputTokens, 1, outputLimit);
        var budgetKey = tenantId is null ? "Platform:AI:Limits:MonthlyTokensPerUser" : "Platform:AI:Limits:MonthlyTokensPerTenant";
        var settingKey = tenantId is null ? "ai.limits.monthlyTokensPerUser" : "ai.limits.monthlyTokensPerTenant";
        var monthlyBudget = await ReadLimitAsync(budgetKey, settingKey, 0, 0, int.MaxValue, cancellationToken);
        var monthStart = new DateTimeOffset(DateTimeOffset.UtcNow.Year, DateTimeOffset.UtcNow.Month, 1, 0, 0, 0, TimeSpan.Zero);
        Guid? reservationId = null;
        if (monthlyBudget > 0)
        {
            var promptBytes = (long)System.Text.Encoding.UTF8.GetByteCount(systemPrompt) + System.Text.Encoding.UTF8.GetByteCount(userPrompt);
            var estimate = promptBytes + 16 + maxOutputTokens;
            reservationId = await ReserveBudgetAsync(userId, tenantId, monthStart, monthlyBudget, estimate, cancellationToken);
        }

        PlatformAiCompletion completion;
        try
        {
            completion = await router.CompleteWithFallbackAsync(systemPrompt, userPrompt, maxOutputTokens, cancellationToken);
        }
        catch
        {
            if (reservationId.HasValue) await ReleaseBudgetReservationAsync(reservationId.Value);
            throw;
        }
        var inputRateKey = $"Platform:AI:Pricing:{completion.Provider}:{completion.Model}:InputPerMillion";
        var outputRateKey = $"Platform:AI:Pricing:{completion.Provider}:{completion.Model}:OutputPerMillion";
        decimal? cost = null;
        if (decimal.TryParse(configuration[inputRateKey], System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out var inputRate) && inputRate >= 0 &&
            decimal.TryParse(configuration[outputRateKey], System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out var outputRate) && outputRate >= 0)
            cost = ((completion.InputTokens * inputRate) + (completion.OutputTokens * outputRate)) / 1_000_000m;

        var usage = new Audorix.Platform.Api.Persistence.PlatformAiUsageEntity
        {
            Id = Guid.NewGuid(), UserId = userId, TenantId = tenantId, Provider = completion.Provider,
            Model = completion.Model, Purpose = purpose, InputTokens = completion.InputTokens,
            OutputTokens = completion.OutputTokens, EstimatedCost = cost, CreatedUtc = DateTimeOffset.UtcNow
        };
        if (reservationId is { } completedReservationId)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var reservation = await db.PlatformAiBudgetReservations.SingleOrDefaultAsync(item => item.Id == completedReservationId, cancellationToken)
                ?? throw new InvalidOperationException("The AI usage budget reservation could not be found.");
            reservation.State = "Completed";
            db.PlatformAiUsage.Add(usage);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        else
        {
            db.PlatformAiUsage.Add(usage);
            await db.SaveChangesAsync(cancellationToken);
        }
        return completion;
    }

    private async Task<Guid> ReserveBudgetAsync(Guid userId, Guid? tenantId, DateTimeOffset monthStart,
        int monthlyBudget, long estimate, CancellationToken cancellationToken)
    {
        const int maximumAttempts = 4;
        for (var attempt = 1; ; attempt++)
        {
            Audorix.Platform.Api.Persistence.PlatformAiBudgetReservationEntity? reservation = null;
            try
            {
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
                var now = DateTimeOffset.UtcNow;
                await db.PlatformAiBudgetReservations
                    .Where(item => item.ExpiresUtc < now.AddDays(-1))
                    .ExecuteDeleteAsync(cancellationToken);

                var usageQuery = db.PlatformAiUsage.AsNoTracking().Where(item => item.CreatedUtc >= monthStart);
                var reservationQuery = db.PlatformAiBudgetReservations.AsNoTracking()
                    .Where(item => item.State == "Reserved" && item.ExpiresUtc > now && item.CreatedUtc >= monthStart);
                if (tenantId is null)
                {
                    usageQuery = usageQuery.Where(item => item.UserId == userId);
                    reservationQuery = reservationQuery.Where(item => item.UserId == userId);
                }
                else
                {
                    usageQuery = usageQuery.Where(item => item.TenantId == tenantId);
                    reservationQuery = reservationQuery.Where(item => item.TenantId == tenantId);
                }

                var usedTokens = await usageQuery.SumAsync(item => (long)item.InputTokens + item.OutputTokens, cancellationToken);
                var reservedTokens = await reservationQuery.SumAsync(item => item.EstimatedTokens, cancellationToken);
                if (usedTokens + reservedTokens + estimate > monthlyBudget)
                    throw new PlatformAiBudgetExceededException(monthlyBudget, usedTokens + reservedTokens);

                reservation = new Audorix.Platform.Api.Persistence.PlatformAiBudgetReservationEntity
                {
                    Id = Guid.NewGuid(), UserId = userId, TenantId = tenantId, EstimatedTokens = estimate,
                    State = "Reserved", CreatedUtc = now, ExpiresUtc = now.AddMinutes(15)
                };
                db.PlatformAiBudgetReservations.Add(reservation);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return reservation.Id;
            }
            catch (Exception exception) when (attempt < maximumAttempts && IsSerializationConflict(exception))
            {
                if (reservation is not null) db.Entry(reservation).State = EntityState.Detached;
                await Task.Delay(TimeSpan.FromMilliseconds(25 * attempt), cancellationToken);
            }
        }
    }

    private async Task ReleaseBudgetReservationAsync(Guid reservationId)
    {
        try
        {
            await db.PlatformAiBudgetReservations
                .Where(item => item.Id == reservationId && item.State == "Reserved")
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.State, "Released"), CancellationToken.None);
        }
        catch
        {
            // A failed release is bounded by the reservation's expiry and is excluded from future quota checks.
        }
    }

    private static bool IsSerializationConflict(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException!)
        {
            if (current is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure }) return true;
            if (current is SqliteException { SqliteErrorCode: 5 or 6 }) return true;
        }
        return false;
    }

    private async Task<int> ReadLimitAsync(string key, string settingKey, int defaultValue, int minimum, int maximum, CancellationToken cancellationToken)
    {
        string? raw;
        if (IsEnvironmentLocked(key)) raw = configuration[key];
        else
        {
            var stored = await db.PlatformSettings.AsNoTracking().Where(item => item.Key == settingKey)
                .Select(item => item.ValueJson).SingleOrDefaultAsync(cancellationToken);
            raw = stored is null ? configuration[key] : JsonSerializer.Deserialize<string>(stored);
        }
        return int.TryParse(raw, out var value) ? Math.Clamp(value, minimum, maximum) : defaultValue;
    }

    private bool IsEnvironmentLocked(string key) => configuration is IConfigurationRoot root && root.Providers.Any(provider =>
        (provider is EnvironmentVariablesConfigurationProvider or CommandLineConfigurationProvider) && provider.TryGet(key, out _));
}

public sealed class PlatformAiBudgetExceededException(long limit, long used)
    : Exception("The configured monthly AI token budget would be exceeded.")
{
    public long Limit { get; } = limit;
    public long Used { get; } = used;
}

public static class PlatformAiProviderEndpoints
{
    public static IEndpointRouteBuilder MapPlatformAiProviderEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var admin = endpoints.MapGroup("/api/platform/ai/provider/admin")
            .RequireAuthorization("platform.settings.manage").WithTags("AI providers");
        admin.MapGet("", (PlatformAiProviderRouter router) => Results.Ok(new
        {
            provider = string.IsNullOrWhiteSpace(router.SelectedProvider) ? "none" : router.SelectedProvider,
            configured = router.IsConfigured,
            model = router.Selected?.Model ?? string.Empty,
            fallbackProviders = router.FallbackProviders,
            availableProviders = router.Candidates.Select(provider => new { provider = provider.ProviderId, model = provider.Model })
        }));
        admin.MapPost("/test", async (HttpContext context, IAntiforgery antiforgery, PlatformAiUsageService usage,
            PlatformTenantContext tenantContext,
            CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            var actor = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (!Guid.TryParse(actor, out var actorId)) return Results.Unauthorized();
            Guid? tenantId;
            try { tenantId = await tenantContext.ResolveAsync(context, actorId, cancellationToken); }
            catch (PlatformTenantAccessException) { return Results.Forbid(); }
            try
            {
                var response = await usage.CompleteAndRecordAsync(actorId, tenantId, "provider-test", "Reply concisely.",
                    "Reply with: provider connection successful.", 48, cancellationToken);
                return Results.Ok(new { provider = response.Provider, model = response.Model, response = response.Text,
                    inputTokens = response.InputTokens, outputTokens = response.OutputTokens });
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (PlatformAiBudgetExceededException exception)
            {
                return Results.Problem(statusCode: StatusCodes.Status429TooManyRequests,
                    title: "AI usage budget reached.", extensions: new Dictionary<string, object?>
                    { ["monthlyTokenLimit"] = exception.Limit, ["tokensUsed"] = exception.Used });
            }
            catch
            {
                return Results.Problem(statusCode: StatusCodes.Status502BadGateway,
                    title: "The configured AI provider could not complete the connection check.");
            }
        });
        admin.MapGet("/usage", async (int? days, Audorix.Platform.Api.Persistence.PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            var windowDays = Math.Clamp(days ?? 30, 1, 365);
            var since = DateTimeOffset.UtcNow.AddDays(-windowDays);
            var usage = await db.PlatformAiUsage.AsNoTracking().Where(item => item.CreatedUtc >= since)
                .GroupBy(item => new { item.Provider, item.Model })
                .Select(group => new
                {
                    group.Key.Provider, group.Key.Model, Calls = group.Count(),
                    InputTokens = group.Sum(item => item.InputTokens), OutputTokens = group.Sum(item => item.OutputTokens),
                    EstimatedCost = group.Sum(item => item.EstimatedCost)
                }).ToListAsync(cancellationToken);
            var window = db.PlatformAiUsage.AsNoTracking().Where(item => item.CreatedUtc >= since);
            var byTenant = await window.GroupBy(item => item.TenantId).Select(group => new
            {
                tenantId = group.Key, Calls = group.Count(),
                InputTokens = group.Sum(item => item.InputTokens), OutputTokens = group.Sum(item => item.OutputTokens),
                EstimatedCost = group.Sum(item => item.EstimatedCost)
            }).OrderByDescending(item => item.Calls).ToListAsync(cancellationToken);
            var byUser = await window.GroupBy(item => item.UserId).Select(group => new
            {
                userId = group.Key, Calls = group.Count(),
                InputTokens = group.Sum(item => item.InputTokens), OutputTokens = group.Sum(item => item.OutputTokens),
                EstimatedCost = group.Sum(item => item.EstimatedCost)
            }).OrderByDescending(item => item.Calls).Take(100).ToListAsync(cancellationToken);
            return Results.Ok(new { days = windowDays, providers = usage, byTenant, byUser });
        });
        return endpoints;
    }
}
