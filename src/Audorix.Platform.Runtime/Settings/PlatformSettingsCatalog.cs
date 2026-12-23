using System.Text.RegularExpressions;

namespace Audorix.Platform.Api.Settings;

public sealed record PlatformSettingDefinition(string Key, string ConfigurationPath, string NameKey, string DescriptionKey, string DefaultValue, bool IsPublic = true);

public sealed class PlatformSettingsCatalog
{
    private readonly IReadOnlyDictionary<string, PlatformSettingDefinition> _settings;
    public IReadOnlyCollection<PlatformSettingDefinition> Settings => _settings.Values.ToArray();

    public PlatformSettingsCatalog()
    {
        var settings = new[]
        {
            new PlatformSettingDefinition("branding.companyName", "Platform:Settings:branding.companyName", "setting.brand.name", "setting.brand.description", "Audorix Platform"),
            new PlatformSettingDefinition("branding.logoUrl", "Platform:Settings:branding.logoUrl", "setting.logo.name", "setting.logo.description", string.Empty),
            new PlatformSettingDefinition("branding.websiteUrl", "Platform:Settings:branding.websiteUrl", "setting.website.name", "setting.website.description", string.Empty),
            new PlatformSettingDefinition("branding.supportUrl", "Platform:Settings:branding.supportUrl", "setting.support.name", "setting.support.description", string.Empty),
            new PlatformSettingDefinition("theme.accentColor", "Platform:Settings:theme.accentColor", "setting.accent.name", "setting.accent.description", "#5f5be7"),
            new PlatformSettingDefinition("theme.defaultMode", "Platform:Settings:theme.defaultMode", "setting.theme.name", "setting.theme.description", "system"),
            new PlatformSettingDefinition("ai.limits.monthlyTokensPerUser", "Platform:AI:Limits:MonthlyTokensPerUser", "setting.ai.userBudget.name", "setting.ai.userBudget.description", "0", false),
            new PlatformSettingDefinition("ai.limits.monthlyTokensPerTenant", "Platform:AI:Limits:MonthlyTokensPerTenant", "setting.ai.tenantBudget.name", "setting.ai.tenantBudget.description", "0", false),
            new PlatformSettingDefinition("ai.limits.maxOutputTokens", "Platform:AI:Limits:MaxOutputTokens", "setting.ai.outputLimit.name", "setting.ai.outputLimit.description", "1024", false)
        };
        _settings = settings.ToDictionary(setting => setting.Key, StringComparer.OrdinalIgnoreCase);
    }

    public bool TryGet(string key, out PlatformSettingDefinition definition) => _settings.TryGetValue(key, out definition!);

    public static string? Validate(PlatformSettingDefinition definition, string? value)
    {
        value ??= string.Empty;
        if (value.Length > 500) return "Value must be at most 500 characters.";
        return definition.Key switch
        {
            "branding.companyName" when string.IsNullOrWhiteSpace(value) || value.Trim().Length > 120 => "Company name is required and must be at most 120 characters.",
            "branding.logoUrl" or "branding.websiteUrl" or "branding.supportUrl" when !IsSafeWebUrl(value) => "Use an absolute http or https URL without embedded credentials.",
            "theme.accentColor" when !Regex.IsMatch(value, "^#[0-9A-Fa-f]{6}$", RegexOptions.CultureInvariant) => "Accent color must use the #RRGGBB format.",
            "theme.defaultMode" when value is not ("system" or "light" or "dark") => "Choose system, light or dark.",
            "ai.limits.monthlyTokensPerUser" or "ai.limits.monthlyTokensPerTenant" when !int.TryParse(value, out var budget) || budget < 0 => "Monthly token limits must be a non-negative whole number; zero means unlimited.",
            "ai.limits.maxOutputTokens" when !int.TryParse(value, out var outputLimit) || outputLimit is < 1 or > 8192 => "Maximum AI output must be a whole number from 1 to 8192.",
            _ => null
        };
    }

    private static bool IsSafeWebUrl(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
               string.IsNullOrEmpty(uri.UserInfo);
    }
}
