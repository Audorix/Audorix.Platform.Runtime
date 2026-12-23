namespace Audorix.Platform.Api.Authorization;

/// <summary>Supplies permission definitions owned by an in-process platform or product module.</summary>
public interface IPlatformPermissionDefinitionSource
{
    IEnumerable<PermissionDefinition> GetPermissions();
}
