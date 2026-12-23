namespace Audorix.Platform.Api.Storage;

public static class PlatformStorageRegistration
{
    public static void AddPlatformObjectStorage(this WebApplicationBuilder builder)
    {
        var provider = builder.Configuration["Platform:Storage:Provider"] ?? "local-directory";
        var localRoot = builder.Configuration["Platform:Storage:Local:RootPath"];
        if (provider.Equals("local-directory", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(localRoot))
            builder.Services.AddSingleton<IPlatformObjectStorage, LocalDirectoryObjectStorage>();
        var s3Enabled = builder.Configuration.GetValue<bool>("Platform:Storage:S3:Enabled");
        if (provider.Equals("s3-compatible", StringComparison.OrdinalIgnoreCase) || s3Enabled)
            builder.Services.AddSingleton<IPlatformObjectStorage, S3CompatibleObjectStorage>();
        builder.Services.AddSingleton<PlatformObjectStorageProviderRegistry>();
        builder.Services.AddScoped<PlatformObjectStorageService>();
    }
}

/// <summary>Resolves registered object-storage adapters by provider ID and the configured default for new uploads.</summary>
public sealed class PlatformObjectStorageProviderRegistry
{
    private readonly IReadOnlyDictionary<string, IPlatformObjectStorage> _providers;

    public PlatformObjectStorageProviderRegistry(IEnumerable<IPlatformObjectStorage> providers, IConfiguration configuration)
    {
        var registered = providers.ToArray();
        _providers = registered.ToDictionary(provider => provider.ProviderId, StringComparer.OrdinalIgnoreCase);
        if (_providers.Count == 0) throw new InvalidOperationException("Register at least one object-storage provider adapter.");
        DefaultProviderId = configuration["Platform:Storage:Provider"] ?? "local-directory";
        if (!_providers.ContainsKey(DefaultProviderId))
            throw new InvalidOperationException($"Default storage provider '{DefaultProviderId}' is not registered. Registered: {string.Join(", ", _providers.Keys)}.");
    }

    public string DefaultProviderId { get; }
    public IReadOnlyCollection<IPlatformObjectStorage> Providers => _providers.Values.ToArray();
    public IPlatformObjectStorage Default => Resolve(DefaultProviderId);

    public bool TryResolve(string providerId, out IPlatformObjectStorage provider) =>
        _providers.TryGetValue(providerId, out provider!);

    public IPlatformObjectStorage Resolve(string providerId) =>
        _providers.TryGetValue(providerId, out var provider)
            ? provider
            : throw new InvalidOperationException($"Storage provider '{providerId}' is not registered.");
}
