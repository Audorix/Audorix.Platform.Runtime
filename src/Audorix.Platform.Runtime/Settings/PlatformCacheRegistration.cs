using Microsoft.Extensions.Caching.StackExchangeRedis;

namespace Audorix.Platform.Api.Settings;

public static class PlatformCacheRegistration
{
    public static void AddPlatformCache(this WebApplicationBuilder builder)
    {
        var provider = (builder.Configuration["Platform:Cache:Provider"] ?? "none").Trim();
        if (provider.Equals("none", StringComparison.OrdinalIgnoreCase)) return;

        if (provider.Equals("memory", StringComparison.OrdinalIgnoreCase))
        {
            builder.Services.AddDistributedMemoryCache();
            return;
        }

        if (provider.Equals("redis", StringComparison.OrdinalIgnoreCase))
        {
            var connection = builder.Configuration["Platform:Cache:Connection"];
            if (string.IsNullOrWhiteSpace(connection))
                throw new InvalidOperationException("Platform:Cache:Connection is required when Platform:Cache:Provider is redis.");
            builder.Services.AddStackExchangeRedisCache(options =>
            {
                options.Configuration = connection;
                options.InstanceName = builder.Configuration["Platform:Cache:InstanceName"] ?? "Audorix:";
            });
            return;
        }

        throw new InvalidOperationException($"Unsupported cache provider '{provider}'. Supported providers are none, memory, and redis.");
    }
}
