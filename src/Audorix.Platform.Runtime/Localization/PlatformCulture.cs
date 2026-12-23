using System.Globalization;

namespace Audorix.Platform.Api.Localization;

public static class PlatformCulture
{
    private static readonly IReadOnlyDictionary<string, string> English = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["error.title"] = "Request could not be completed",
        ["feature.notFound"] = "The requested feature does not exist.",
        ["feature.unavailable"] = "This feature is currently unavailable.",
        ["feature.sampleReady"] = "The feature endpoint is available.",
        ["module.platform.name"] = "Platform", ["module.platform.description"] = "Shared account, notification, support and administration capabilities.",
        ["module.support.name"] = "Support", ["module.support.description"] = "Customer support tools and assigned conversations.",
        ["module.localization.name"] = "Localization", ["module.localization.description"] = "Add and manage language catalogs for the application.",
        ["module.files.name"] = "Files", ["module.files.description"] = "Browse and manage authorized tenant files.",
        ["feature.profile.name"] = "Profile", ["feature.profile.description"] = "Account profile and preferences.",
        ["feature.notifications.name"] = "Notifications", ["feature.notifications.description"] = "Application notifications.",
        ["feature.support.name"] = "Support", ["feature.support.description"] = "Customer support workspace.",
        ["feature.audit.name"] = "Audit log", ["feature.audit.description"] = "Administrative activity history.",
        ["feature.supportInbox.name"] = "Support inbox", ["feature.supportInbox.description"] = "Assigned support conversations."
        ,["feature.files.name"] = "File explorer", ["feature.files.description"] = "Browse and manage authorized tenant files."
        ,["feature.localization.catalog.name"] = "Localization catalogs", ["feature.localization.catalog.description"] = "Serve translated catalogs and choose available languages."
        ,["feature.localization.manage.name"] = "Manage translations", ["feature.localization.manage.description"] = "Add languages and manage translated text."
        ,["feature.product.tenantNotes.name"] = "Tenant notes", ["feature.product.tenantNotes.description"] = "Create and manage sample notes inside the selected tenant."
        ,["permission.users.view.name"] = "View users", ["permission.users.view.description"] = "See platform user accounts."
        ,["permission.users.manage.name"] = "Manage users", ["permission.users.manage.description"] = "Invite, update, suspend and restore user accounts."
        ,["permission.profile.view.name"] = "View profile", ["permission.profile.view.description"] = "View account profile and preferences."
        ,["permission.notifications.view.name"] = "View notifications", ["permission.notifications.view.description"] = "Read platform notifications."
        ,["permission.access.manage.name"] = "Manage access", ["permission.access.manage.description"] = "Manage groups, roles, memberships and permission grants."
        ,["permission.settings.manage.name"] = "Manage settings", ["permission.settings.manage.description"] = "Change platform settings and provider configuration."
        ,["permission.features.manage.name"] = "Manage features", ["permission.features.manage.description"] = "Change module and feature availability."
        ,["permission.audit.view.name"] = "View audit log", ["permission.audit.view.description"] = "Review administrative activity history."
        ,["permission.support.view.name"] = "View support conversations", ["permission.support.view.description"] = "Read assigned support conversations."
        ,["permission.support.manage.name"] = "Manage support conversations", ["permission.support.manage.description"] = "Assign and respond to support conversations."
        ,["permission.tenant.access.manage.name"] = "Manage tenant access", ["permission.tenant.access.manage.description"] = "Manage groups, roles, memberships and permission grants within the selected tenant."
        ,["permission.license.manage.name"] = "Manage Pro licenses", ["permission.license.manage.description"] = "Activate and inspect this installation's Pro module license."
    };

    private static readonly IReadOnlyDictionary<string, string> Spanish = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["error.title"] = "No se pudo completar la solicitud",
        ["feature.notFound"] = "La función solicitada no existe.",
        ["feature.unavailable"] = "Esta función no está disponible actualmente.",
        ["feature.sampleReady"] = "El punto de acceso de la función está disponible.",
        ["module.platform.name"] = "Plataforma", ["module.platform.description"] = "Capacidades compartidas de cuenta, notificaciones, soporte y administración.",
        ["module.support.name"] = "Soporte", ["module.support.description"] = "Herramientas de atención al cliente y conversaciones asignadas.",
        ["module.files.name"] = "Archivos", ["module.files.description"] = "Explora y administra archivos autorizados del tenant.",
        ["feature.profile.name"] = "Perfil", ["feature.profile.description"] = "Perfil de la cuenta y preferencias.",
        ["feature.notifications.name"] = "Notificaciones", ["feature.notifications.description"] = "Notificaciones de la aplicación.",
        ["feature.support.name"] = "Soporte", ["feature.support.description"] = "Espacio de trabajo de soporte al cliente.",
        ["feature.audit.name"] = "Registro de auditoría", ["feature.audit.description"] = "Historial de actividad administrativa.",
        ["feature.supportInbox.name"] = "Bandeja de soporte", ["feature.supportInbox.description"] = "Conversaciones de soporte asignadas."
        ,["feature.files.name"] = "Explorador de archivos", ["feature.files.description"] = "Explora y administra archivos autorizados del tenant."
        ,["feature.localization.catalog.name"] = "Cat\u00e1logos de localizaci\u00f3n", ["feature.localization.catalog.description"] = "Publicar cat\u00e1logos traducidos y elegir los idiomas disponibles."
        ,["feature.localization.manage.name"] = "Administrar traducciones", ["feature.localization.manage.description"] = "A\u00f1adir idiomas y administrar textos traducidos."
        ,["feature.product.tenantNotes.name"] = "Notas del tenant", ["feature.product.tenantNotes.description"] = "Crea y administra notas de ejemplo en el tenant seleccionado."
        ,["permission.users.view.name"] = "Ver usuarios", ["permission.users.view.description"] = "Consultar las cuentas de usuario de la plataforma."
        ,["permission.users.manage.name"] = "Administrar usuarios", ["permission.users.manage.description"] = "Invitar, actualizar, suspender y restaurar cuentas de usuario."
        ,["permission.profile.view.name"] = "Ver perfil", ["permission.profile.view.description"] = "Consultar el perfil de la cuenta y sus preferencias."
        ,["permission.notifications.view.name"] = "Ver notificaciones", ["permission.notifications.view.description"] = "Leer las notificaciones de la plataforma."
        ,["permission.access.manage.name"] = "Administrar accesos", ["permission.access.manage.description"] = "Administrar grupos, roles, miembros y permisos."
        ,["permission.settings.manage.name"] = "Administrar configuración", ["permission.settings.manage.description"] = "Cambiar la configuración de la plataforma y de los proveedores."
        ,["permission.features.manage.name"] = "Administrar funciones", ["permission.features.manage.description"] = "Cambiar la disponibilidad de módulos y funciones."
        ,["permission.audit.view.name"] = "Ver registro de auditoría", ["permission.audit.view.description"] = "Consultar el historial de actividad administrativa."
        ,["permission.support.view.name"] = "Ver conversaciones de soporte", ["permission.support.view.description"] = "Leer las conversaciones de soporte asignadas."
        ,["permission.support.manage.name"] = "Administrar conversaciones de soporte", ["permission.support.manage.description"] = "Asignar y responder a conversaciones de soporte."
        ,["permission.tenant.access.manage.name"] = "Administrar accesos del tenant", ["permission.tenant.access.manage.description"] = "Administrar grupos, roles, miembros y permisos dentro del tenant seleccionado."
        ,["permission.license.manage.name"] = "Administrar licencias Pro", ["permission.license.manage.description"] = "Activar y consultar la licencia Pro de esta instalación."
    };

    private static readonly IReadOnlyDictionary<string, string> Romanian = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["error.title"] = "Solicitarea nu a putut fi finalizată",
        ["feature.notFound"] = "Funcția solicitată nu există.",
        ["feature.unavailable"] = "Această funcție nu este disponibilă momentan.",
        ["feature.sampleReady"] = "Punctul de acces al funcției este disponibil.",
        ["module.platform.name"] = "Platformă", ["module.platform.description"] = "Funcții comune pentru cont, notificări, asistență și administrare.",
        ["module.support.name"] = "Asistență", ["module.support.description"] = "Instrumente de asistență pentru clienți și conversații atribuite.",
        ["module.files.name"] = "Fișiere", ["module.files.description"] = "Răsfoiește și gestionează fișierele autorizate ale tenantului.",
        ["feature.profile.name"] = "Profil", ["feature.profile.description"] = "Profilul contului și preferințele.",
        ["feature.notifications.name"] = "Notificări", ["feature.notifications.description"] = "Notificări ale aplicației.",
        ["feature.support.name"] = "Asistență", ["feature.support.description"] = "Spațiu de lucru pentru asistența clienților.",
        ["feature.audit.name"] = "Jurnal de audit", ["feature.audit.description"] = "Istoricul activităților administrative.",
        ["feature.supportInbox.name"] = "Mesaje de asistență", ["feature.supportInbox.description"] = "Conversații de asistență atribuite."
        ,["feature.files.name"] = "Explorer de fișiere", ["feature.files.description"] = "Răsfoiește și gestionează fișierele autorizate ale tenantului."
        ,["feature.localization.catalog.name"] = "Cataloage de localizare", ["feature.localization.catalog.description"] = "Ofer\u0103 cataloage traduse \u0219i permite alegerea limbilor disponibile."
        ,["feature.localization.manage.name"] = "Gestionare traduceri", ["feature.localization.manage.description"] = "Adaug\u0103 limbi \u0219i gestioneaz\u0103 textele traduse."
        ,["feature.product.tenantNotes.name"] = "Note tenant", ["feature.product.tenantNotes.description"] = "Creeaza si gestioneaza note demonstrative in tenantul selectat."
        ,["permission.users.view.name"] = "Vizualizare utilizatori", ["permission.users.view.description"] = "Vizualizarea conturilor de utilizator ale platformei."
        ,["permission.users.manage.name"] = "Administrare utilizatori", ["permission.users.manage.description"] = "Invitarea, actualizarea, suspendarea și reactivarea conturilor."
        ,["permission.profile.view.name"] = "Vizualizare profil", ["permission.profile.view.description"] = "Vizualizarea profilului contului și a preferințelor."
        ,["permission.notifications.view.name"] = "Vizualizare notificări", ["permission.notifications.view.description"] = "Citirea notificărilor platformei."
        ,["permission.access.manage.name"] = "Administrare acces", ["permission.access.manage.description"] = "Administrarea grupurilor, rolurilor, membrilor și permisiunilor."
        ,["permission.settings.manage.name"] = "Administrare setări", ["permission.settings.manage.description"] = "Modificarea setărilor platformei și ale furnizorilor."
        ,["permission.features.manage.name"] = "Administrare funcții", ["permission.features.manage.description"] = "Modificarea disponibilității modulelor și funcțiilor."
        ,["permission.audit.view.name"] = "Vizualizare jurnal de audit", ["permission.audit.view.description"] = "Consultarea istoricului activităților administrative."
        ,["permission.support.view.name"] = "Vizualizare conversații de asistență", ["permission.support.view.description"] = "Citirea conversațiilor de asistență atribuite."
        ,["permission.support.manage.name"] = "Administrare conversații de asistență", ["permission.support.manage.description"] = "Atribuirea și gestionarea conversațiilor de asistență."
        ,["permission.tenant.access.manage.name"] = "Administrare acces tenant", ["permission.tenant.access.manage.description"] = "Administrarea grupurilor, rolurilor, membrilor si permisiunilor in tenantul selectat."
        ,["permission.license.manage.name"] = "Administrare licențe Pro", ["permission.license.manage.description"] = "Activarea și consultarea licenței Pro pentru această instalare."
    };

    public static CultureInfo Resolve(string? requested, string? acceptLanguage, string? preferredLanguage = null)
    {
        var candidate = Normalize(requested) ?? Normalize(preferredLanguage);
        if (candidate is null && !string.IsNullOrWhiteSpace(acceptLanguage))
        {
            candidate = acceptLanguage.Split(',').Select((part, index) =>
                {
                    var segments = part.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    var language = segments.Length == 0 ? null : Normalize(segments[0]);
                    var quality = 1d;
                    foreach (var parameter in segments.Skip(1))
                    {
                        if (!parameter.StartsWith("q=", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!double.TryParse(parameter.AsSpan(2), NumberStyles.AllowDecimalPoint,
                                CultureInfo.InvariantCulture, out quality)) quality = 0;
                        break;
                    }
                    return (language, quality, index);
                })
                .Where(item => item.language is not null && item.quality > 0)
                .OrderByDescending(item => item.quality).ThenBy(item => item.index)
                .Select(item => item.language).FirstOrDefault();
        }

        return CultureInfo.GetCultureInfo(candidate ?? "en");
    }

    public static string Get(string key, CultureInfo culture)
    {
        var catalog = culture.TwoLetterISOLanguageName switch
        {
            "es" => Spanish,
            "ro" => Romanian,
            _ => English
        };
        return catalog.TryGetValue(key, out var translated) ? translated : English.GetValueOrDefault(key, key);
    }

    private static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var tag = value.Trim().Replace('_', '-').Split('-')[0].ToLowerInvariant();
        return tag is "en" or "es" or "ro" ? tag : null;
    }
}

