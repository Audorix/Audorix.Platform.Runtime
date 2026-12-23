using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Features;

public sealed record ModuleDefinition(
    string Id,
    string NameKey,
    string DescriptionKey,
    bool DefaultVisible,
    bool DefaultEnabled,
    string? ParentModuleId = null);

public sealed record FeatureDefinition(
    string Id,
    string ModuleId,
    string NameKey,
    string DescriptionKey,
    bool DefaultVisible,
    bool DefaultEnabled,
    string? ParentFeatureId = null,
    IReadOnlyList<string>? Dependencies = null,
    string? RequiredPermissionKey = null);

public interface IPlatformFeatureDefinitionSource
{
    IEnumerable<FeatureDefinition> GetFeatures();
}

public interface IPlatformModuleDefinitionSource
{
    IEnumerable<ModuleDefinition> GetModules();
}

public sealed record EffectivePolicyState(
    bool Visible,
    bool Enabled,
    string Reason,
    IReadOnlyList<string> Dependencies);

public sealed record FeatureCatalogItem(string Id, string Name, string Description, EffectivePolicyState State);
public sealed record ModuleCatalogItem(string Id, string Name, string Description, EffectivePolicyState State, IReadOnlyList<FeatureCatalogItem> Features);

public sealed class ModuleCatalog
{
    private readonly IReadOnlyDictionary<string, ModuleDefinition> _modules;
    public IReadOnlyCollection<ModuleDefinition> Modules => _modules.Values.ToArray();

    public ModuleCatalog(IEnumerable<ModuleDefinition> modules)
    {
        var values = modules.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var module in values.Values)
            if (module.ParentModuleId is { } parent && !values.ContainsKey(parent))
                throw new InvalidOperationException($"Module '{module.Id}' references unknown parent '{parent}'.");

        ValidateAcyclic(values, module => module.ParentModuleId is { } parent ? [parent] : []);
        _modules = values;
    }

    public bool TryGet(string id, out ModuleDefinition module) => _modules.TryGetValue(id, out module!);

    private static void ValidateAcyclic<T>(IReadOnlyDictionary<string, T> values, Func<T, IEnumerable<string>> dependencies)
    {
        var complete = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Visit(string id)
        {
            if (complete.Contains(id)) return;
            if (!active.Add(id)) throw new InvalidOperationException($"Catalog dependency cycle includes '{id}'.");
            foreach (var dependency in dependencies(values[id])) Visit(dependency);
            active.Remove(id);
            complete.Add(id);
        }

        foreach (var id in values.Keys) Visit(id);
    }

    internal static void ValidateFeatureGraph(IReadOnlyDictionary<string, FeatureDefinition> values)
    {
        var complete = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Visit(string id)
        {
            if (complete.Contains(id)) return;
            if (!active.Add(id)) throw new InvalidOperationException($"Feature dependency cycle includes '{id}'.");
            var feature = values[id];
            if (feature.ParentFeatureId is { } parent) Visit(parent);
            foreach (var dependency in feature.Dependencies ?? []) Visit(dependency);
            active.Remove(id);
            complete.Add(id);
        }

        foreach (var id in values.Keys) Visit(id);
    }
}

public sealed class FeatureCatalog
{
    private readonly IReadOnlyDictionary<string, FeatureDefinition> _features;
    public IReadOnlyCollection<FeatureDefinition> Features => _features.Values.ToArray();

    public FeatureCatalog(ModuleCatalog modules, IEnumerable<FeatureDefinition> features)
    {
        var values = features.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var feature in values.Values)
        {
            if (!modules.TryGet(feature.ModuleId, out _))
                throw new InvalidOperationException($"Feature '{feature.Id}' references unknown module '{feature.ModuleId}'.");
            if (feature.ParentFeatureId is { } parent && !values.ContainsKey(parent))
                throw new InvalidOperationException($"Feature '{feature.Id}' references unknown parent '{parent}'.");
            foreach (var dependency in feature.Dependencies ?? [])
                if (!values.ContainsKey(dependency)) throw new InvalidOperationException($"Feature '{feature.Id}' references unknown dependency '{dependency}'.");
        }

        ModuleCatalog.ValidateFeatureGraph(values);
        _features = values;
    }

    public bool TryGet(string id, out FeatureDefinition feature) => _features.TryGetValue(id, out feature!);

    public static ModuleCatalog CreateDefaultModules(IEnumerable<IPlatformModuleDefinitionSource>? extensionSources = null) => new(new ModuleDefinition[]
    {
        new ModuleDefinition("platform", "module.platform.name", "module.platform.description", true, true),
        new ModuleDefinition("support", "module.support.name", "module.support.description", true, true, "platform")
    }.Concat((extensionSources ?? []).SelectMany(source => source.GetModules())));

    public static FeatureCatalog CreateDefault(ModuleCatalog modules, IEnumerable<IPlatformFeatureDefinitionSource>? extensionSources = null) => new(modules, new FeatureDefinition[]
    {
        new("platform.profile", "platform", "feature.profile.name", "feature.profile.description", true, true, RequiredPermissionKey: "platform.profile.view"),
        new("platform.notifications", "platform", "feature.notifications.name", "feature.notifications.description", true, true, RequiredPermissionKey: "platform.notifications.view"),
        new("platform.support", "platform", "feature.support.name", "feature.support.description", true, true, RequiredPermissionKey: "support.conversations.view"),
        new("platform.support.inbox", "support", "feature.supportInbox.name", "feature.supportInbox.description", true, true, "platform.support", RequiredPermissionKey: "support.conversations.view"),
    }.Concat((extensionSources ?? []).SelectMany(source => source.GetFeatures())));
}

/// <summary>Resolves configured defaults and persisted platform/tenant restrictions for the current request.</summary>
public sealed class FeaturePolicyResolver(ModuleCatalog modules, FeatureCatalog catalog, IConfiguration configuration,
    Audorix.Platform.Api.Persistence.PlatformDbContext db)
{
    private readonly Dictionary<string, Dictionary<string, (FeaturePolicyEntity? Global, FeaturePolicyEntity? Tenant)>> _requestSnapshots = new(StringComparer.OrdinalIgnoreCase);

    public async Task<EffectivePolicyState> ResolveModuleAsync(string moduleId, Guid? tenantId = null, CancellationToken ct = default)
    {
        var rows = await LoadPoliciesAsync(tenantId, ct);
        if (!modules.TryGet(moduleId, out var module)) return new(false, false, "unknown-module", []);
        return ResolveModuleCore(module, rows, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    public async Task<EffectivePolicyState> ResolveAsync(string featureId, Guid? tenantId = null, CancellationToken ct = default)
    {
        var rows = await LoadPoliciesAsync(tenantId, ct);
        if (!catalog.TryGet(featureId, out var feature)) return new(false, false, "unknown-feature", []);
        return ResolveCore(feature, rows, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    private async Task<Dictionary<string, (FeaturePolicyEntity? Global, FeaturePolicyEntity? Tenant)>> LoadPoliciesAsync(Guid? tenantId, CancellationToken ct)
    {
        var scopeKey = tenantId?.ToString("D") ?? "platform";
        if (_requestSnapshots.TryGetValue(scopeKey, out var snapshot)) return snapshot;
        var global = await db.FeaturePolicies.AsNoTracking().Where(item => item.ScopeKey == "platform").ToArrayAsync(ct);
        var tenant = tenantId is null ? [] : await db.FeaturePolicies.AsNoTracking().Where(item => item.TenantId == tenantId).ToArrayAsync(ct);
        snapshot = global.Concat(tenant).GroupBy(item => $"{item.TargetType}:{item.TargetId}", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key,
                group => (group.FirstOrDefault(item => item.TenantId is null), group.FirstOrDefault(item => item.TenantId is not null)),
                StringComparer.OrdinalIgnoreCase);
        _requestSnapshots[scopeKey] = snapshot;
        return snapshot;
    }

    private EffectivePolicyState ResolveModuleCore(ModuleDefinition module,
        IReadOnlyDictionary<string, (FeaturePolicyEntity? Global, FeaturePolicyEntity? Tenant)> rows, HashSet<string> visited)
    {
        if (!visited.Add(module.Id)) return new(false, false, "module-cycle", []);
        var section = configuration.GetSection($"Platform:Modules:{module.Id}");
        var visible = section.GetValue("Visible", module.DefaultVisible);
        var enabled = section.GetValue("Enabled", module.DefaultEnabled);
        if (rows.TryGetValue($"module:{module.Id}", out var policy))
        {
            if (policy.Global?.Visible is { } globalVisible) visible = globalVisible;
            if (policy.Global?.Enabled is { } globalEnabled) enabled = globalEnabled;
            visible &= policy.Tenant?.Visible ?? true;
            enabled &= policy.Tenant?.Enabled ?? true;
        }
        var dependencies = new List<string>();
        var reason = enabled ? "enabled" : "globally-disabled";

        if (module.ParentModuleId is { } parentId && modules.TryGet(parentId, out var parent))
        {
            var parentState = ResolveModuleCore(parent, rows, visited);
            visible &= parentState.Visible;
            enabled &= parentState.Enabled;
            dependencies.Add(parentId);
            if (!parentState.Enabled) reason = "parent-disabled";
        }

        visited.Remove(module.Id);
        return new(visible, enabled, reason, dependencies);
    }

    private EffectivePolicyState ResolveCore(FeatureDefinition feature,
        IReadOnlyDictionary<string, (FeaturePolicyEntity? Global, FeaturePolicyEntity? Tenant)> rows, HashSet<string> visited)
    {
        if (!visited.Add(feature.Id)) return new(false, false, "feature-cycle", []);
        var dependencies = new List<string>();
        var section = configuration.GetSection($"Platform:Features:{feature.Id}");
        var visible = section.GetValue("Visible", feature.DefaultVisible);
        var enabled = section.GetValue("Enabled", feature.DefaultEnabled);
        if (rows.TryGetValue($"feature:{feature.Id}", out var policy))
        {
            if (policy.Global?.Visible is { } globalVisible) visible = globalVisible;
            if (policy.Global?.Enabled is { } globalEnabled) enabled = globalEnabled;
            visible &= policy.Tenant?.Visible ?? true;
            enabled &= policy.Tenant?.Enabled ?? true;
        }
        var reason = enabled ? "enabled" : "globally-disabled";

        var moduleState = ResolveModuleCore(modules.TryGet(feature.ModuleId, out var module) ? module : throw new InvalidOperationException("Feature module missing."), rows, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        visible &= moduleState.Visible;
        enabled &= moduleState.Enabled;
        if (!moduleState.Enabled) reason = "module-disabled";
        dependencies.AddRange(moduleState.Dependencies);

        if (feature.ParentFeatureId is { } parentId && catalog.TryGet(parentId, out var parent))
        {
            var parentState = ResolveCore(parent, rows, visited);
            visible &= parentState.Visible;
            enabled &= parentState.Enabled;
            dependencies.Add(parentId);
            if (!parentState.Enabled) reason = "parent-disabled";
        }

        foreach (var dependencyId in feature.Dependencies ?? [])
        {
            dependencies.Add(dependencyId);
            if (!catalog.TryGet(dependencyId, out var dependency) || !ResolveCore(dependency, rows, visited).Enabled)
            {
                enabled = false;
                reason = "dependency-disabled";
            }
        }

        visited.Remove(feature.Id);
        return new(visible, enabled, reason, dependencies.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }
}
