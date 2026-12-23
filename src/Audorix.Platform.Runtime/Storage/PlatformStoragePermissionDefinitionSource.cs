using Audorix.Platform.Api.Authorization;

namespace Audorix.Platform.Api.Storage;

public sealed class PlatformStoragePermissionDefinitionSource : IPlatformPermissionDefinitionSource
{
    public IEnumerable<PermissionDefinition> GetPermissions() =>
    [
        new PermissionDefinition("platform.storage.manage", "permission.storage.manage.name", "permission.storage.manage.description", true,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = "Manage object storage",
                ["es"] = "Administrar el almacenamiento de objetos",
                ["ro"] = "Gestionați stocarea obiectelor"
            },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = "Inspect managed-object storage and run provider migrations.",
                ["es"] = "Consultar el almacenamiento de objetos y ejecutar migraciones entre proveedores.",
                ["ro"] = "Inspectați stocarea obiectelor și executați migrări între furnizori."
            })
    ];
}
