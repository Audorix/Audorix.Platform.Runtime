namespace Audorix.Platform.Api.Modules;

public enum PlatformModuleEdition
{
    Core,
    Community,
    Pro,
    Product
}

/// <summary>Stable package and dependency metadata published by an installed module.</summary>
public sealed record PlatformModuleDescriptor(
    string Id,
    string Name,
    IReadOnlyList<string> DependsOn,
    PlatformModuleEdition Edition = PlatformModuleEdition.Core,
    string? PackageId = null,
    string? Version = null,
    string? EntitlementId = null)
{
    // Keep the original constructor available to already-compiled product modules.
    public PlatformModuleDescriptor(string id, string name, IReadOnlyList<string> dependsOn)
        : this(id, name, dependsOn, PlatformModuleEdition.Core, null, null, null)
    {
    }

    public void Deconstruct(out string id, out string name, out IReadOnlyList<string> dependsOn)
    {
        id = Id;
        name = Name;
        dependsOn = DependsOn;
    }
}

/// <summary>A deployable boundary inside the platform host. Modules communicate through in-process services and contracts.</summary>
public interface IPlatformModule
{
    PlatformModuleDescriptor Descriptor { get; }
    void RegisterServices(WebApplicationBuilder builder);
    void MapEndpoints(IEndpointRouteBuilder endpoints);
}

public sealed class PlatformModuleManifest(IReadOnlyList<PlatformModuleDescriptor> modules)
{
    public IReadOnlyList<PlatformModuleDescriptor> Modules { get; } = modules;
}

/// <summary>Collects optional modules supplied by product code or installed module packages.</summary>
public sealed class PlatformModuleRegistrationBuilder
{
    private readonly List<IPlatformModule> _modules = [];

    public PlatformModuleRegistrationBuilder Add(IPlatformModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        _modules.Add(module);
        return this;
    }

    public PlatformModuleRegistrationBuilder Add(Func<IPlatformModule> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return Add(factory() ?? throw new InvalidOperationException("A module factory returned null."));
    }

    public PlatformModuleRegistrationBuilder Add<TModule>()
        where TModule : IPlatformModule, new() => Add(new TModule());

    public IReadOnlyList<IPlatformModule> Build() => _modules.ToArray();
}

public static class PlatformModuleComposition
{
    public static void AddPlatformModules(this WebApplicationBuilder builder, IEnumerable<IPlatformModule>? productModules = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        IPlatformModule[] discovered =
        [
            new PersistencePlatformModule(),
            new AccessControlPlatformModule(),
            new IdentityPlatformModule(),
            new ProfilePlatformModule(),
            new SettingsPlatformModule(),
            new FeatureCatalogPlatformModule(),
            new TenantPlatformModule(),
            new PlatformNotificationsModule(),
            new PlatformSupportModule(),
            new StoragePlatformModule(),
            new PlatformBillingModule(),
            new HealthPlatformModule()
        ];
        if (productModules is not null) discovered = [.. discovered, .. productModules];

        RegisterModules(builder, discovered);
    }

    /// <summary>Registers built-in platform modules plus explicitly selected package/product modules.</summary>
    public static void AddPlatformModules(this WebApplicationBuilder builder, Action<PlatformModuleRegistrationBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        var registration = new PlatformModuleRegistrationBuilder();
        configure(registration);
        AddPlatformModules(builder, registration.Build().AsEnumerable());
    }

    private static void RegisterModules(WebApplicationBuilder builder, IEnumerable<IPlatformModule> discovered)
    {
        var ordered = SortAndValidate(discovered);
        foreach (var module in ordered) module.RegisterServices(builder);
        builder.Services.AddSingleton<IReadOnlyList<IPlatformModule>>(ordered);
        builder.Services.AddSingleton(new PlatformModuleManifest(ordered.Select(module => module.Descriptor).ToArray()));
    }

    public static void MapPlatformModules(this WebApplication app)
    {
        app.UseRateLimiter();
        app.Use(async (context, next) =>
        {
            try { await next(context); }
            catch (PlatformTenantAccessException) when (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { error = "tenant-access-denied" }, context.RequestAborted);
            }
        });

        var modules = app.Services.GetRequiredService<IReadOnlyList<IPlatformModule>>();
        foreach (var module in modules) module.MapEndpoints(app);
    }

    private static IReadOnlyList<IPlatformModule> SortAndValidate(IEnumerable<IPlatformModule> discovered)
    {
        var modules = new Dictionary<string, IPlatformModule>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in discovered)
        {
            ArgumentNullException.ThrowIfNull(module);
            var descriptor = module.Descriptor ?? throw new InvalidOperationException("A platform module must provide a descriptor.");
            if (string.IsNullOrWhiteSpace(descriptor.Id) || descriptor.Id.Any(character =>
                    !(char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_')))
                throw new InvalidOperationException("Platform module IDs must use only ASCII letters, numbers, '.', '-' or '_'.");
            if (string.IsNullOrWhiteSpace(descriptor.Name))
                throw new InvalidOperationException($"Platform module '{descriptor.Id}' must provide a display name.");
            if (!Enum.IsDefined(descriptor.Edition))
                throw new InvalidOperationException($"Platform module '{descriptor.Id}' declares an unknown edition.");
            if (descriptor.DependsOn is null)
                throw new InvalidOperationException($"Platform module '{descriptor.Id}' must declare its dependencies, even when the list is empty.");
            if (descriptor.Edition == PlatformModuleEdition.Pro && string.IsNullOrWhiteSpace(descriptor.EntitlementId))
                throw new InvalidOperationException($"Pro module '{descriptor.Id}' must declare an entitlement ID.");
            if (!modules.TryAdd(descriptor.Id, module))
                throw new InvalidOperationException($"Platform module ID '{descriptor.Id}' is registered more than once.");
        }

        foreach (var module in modules.Values)
        {
            foreach (var dependency in module.Descriptor.DependsOn)
                if (!modules.ContainsKey(dependency))
                    throw new InvalidOperationException($"Platform module '{module.Descriptor.Id}' depends on missing module '{dependency}'.");
        }

        var ordered = new List<IPlatformModule>();
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var complete = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Visit(string id)
        {
            if (complete.Contains(id)) return;
            if (!active.Add(id)) throw new InvalidOperationException($"Platform module dependency cycle includes '{id}'.");
            foreach (var dependency in modules[id].Descriptor.DependsOn) Visit(dependency);
            active.Remove(id);
            complete.Add(id);
            ordered.Add(modules[id]);
        }

        foreach (var id in modules.Keys.OrderBy(value => value, StringComparer.Ordinal)) Visit(id);
        return ordered;
    }
}
