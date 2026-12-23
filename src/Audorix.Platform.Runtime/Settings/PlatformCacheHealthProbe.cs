using Microsoft.Extensions.Caching.Distributed;

namespace Audorix.Platform.Api.Settings;

public sealed class PlatformCacheHealthProbe(IConfiguration configuration, IServiceProvider services)
{
    public async Task<(bool Ready, string State)> CheckAsync(CancellationToken cancellationToken)
    {
        var provider = configuration["Platform:Cache:Provider"] ?? "none";
        if (provider.Equals("none", StringComparison.OrdinalIgnoreCase)) return (true, "disabled");

        var cache = services.GetService<IDistributedCache>();
        if (cache is null) return (false, "not-registered");

        var key = $"platform-health:{Guid.NewGuid():N}";
        var value = Guid.NewGuid().ToString("N");
        try
        {
            await cache.SetStringAsync(key, value, new DistributedCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(15)
            }, cancellationToken);
            var stored = await cache.GetStringAsync(key, cancellationToken);
            await cache.RemoveAsync(key, cancellationToken);
            return stored == value ? (true, "ready") : (false, "read-write-failed");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return (false, "unavailable");
        }
    }
}
