using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Data.Common;
using Audorix.Platform.Api.Authorization;
using Microsoft.AspNetCore.DataProtection;

namespace Audorix.Platform.Api.Persistence;

public static class PlatformPersistenceRegistration
{
    public static void AddPlatformPersistence(this WebApplicationBuilder builder)
    {
        var keyDirectory = builder.Configuration["Platform:Security:DataProtectionKeyDirectory"];
        if (string.IsNullOrWhiteSpace(keyDirectory))
        {
            if (!builder.Environment.IsDevelopment())
                throw new InvalidOperationException("Configure Platform:Security:DataProtectionKeyDirectory to a persistent shared directory outside Development.");
            keyDirectory = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "data-protection-keys");
        }
        Directory.CreateDirectory(keyDirectory);
        builder.Services.AddDataProtection()
            .SetApplicationName("Audorix.Platform")
            .PersistKeysToFileSystem(new DirectoryInfo(keyDirectory));

        var database = PlatformDatabaseOptions.Resolve(builder.Configuration, builder.Environment);
        builder.Services.AddSingleton(database);
        builder.Services.AddScoped<DbConnection>(services => services.GetRequiredService<PlatformDatabaseOptions>().CreateConnection());
        builder.Services.AddDbContext<PlatformDbContext>((services, options) =>
        {
            var databaseOptions = services.GetRequiredService<PlatformDatabaseOptions>();
            databaseOptions.Configure(options, services.GetRequiredService<DbConnection>());
        });

        builder.Services.AddIdentityCore<PlatformUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 12;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddRoles<PlatformRole>()
            .AddEntityFrameworkStores<PlatformDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders();
        builder.Services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromHours(2));
        builder.Services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.FromMinutes(5));

        builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        builder.AddConfiguredOpenIdConnectProviders();
        builder.Services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = "Audorix.Platform.Session";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;
            options.SlidingExpiration = true;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        });

        builder.Services.AddAuthorization();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddAntiforgery(options => options.HeaderName = "X-CSRF-TOKEN");
        builder.Services.AddScoped<IAccessControlSnapshotStore, EfAccessControlSnapshotStore>();
        builder.Services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, PermissionAuthorizationHandler>();
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("platform.access.manage", policy =>
                policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("platform.access.manage")));
            options.AddPolicy("platform.settings.manage", policy =>
                policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("platform.settings.manage")));
            options.AddPolicy("platform.features.manage", policy =>
                policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("platform.features.manage")));
            options.AddPolicy("platform.work.manage", policy =>
                policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("platform.work.manage")));
            options.AddPolicy("platform.storage.manage", policy =>
                policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("platform.storage.manage")));
            options.AddPolicy("platform.audit.view", policy =>
                policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("platform.audit.view")));
            options.AddPolicy("platform.notifications.view", policy =>
                policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("platform.notifications.view")));
            options.AddPolicy("support.conversations.view", policy =>
                policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("support.conversations.view", UseTenantContext: true)));
            options.AddPolicy("support.conversations.manage", policy =>
                policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("support.conversations.manage", UseTenantContext: true)));
            options.AddPolicy("tenant.access.manage", policy =>
                policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement("tenant.access.manage", RequiresTenant: true)));
        });
    }
}
