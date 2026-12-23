using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Identity;

namespace Audorix.Platform.Api.Authorization;

public sealed record ExternalAuthenticationProvider(string Id, string Scheme, string DisplayName);

public sealed class ExternalAuthenticationCatalog(IEnumerable<ExternalAuthenticationProvider> providers)
{
    public IReadOnlyList<ExternalAuthenticationProvider> Providers { get; } = providers.ToArray();

    public bool TryGetById(string id, out ExternalAuthenticationProvider provider)
    {
        provider = Providers.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase))!;
        return provider is not null;
    }

    public bool TryGetByScheme(string scheme, out ExternalAuthenticationProvider provider)
    {
        provider = Providers.FirstOrDefault(item => string.Equals(item.Scheme, scheme, StringComparison.Ordinal))!;
        return provider is not null;
    }
}

public static partial class ExternalAuthenticationRegistration
{
    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,31}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProviderIdPattern();

    public static void AddConfiguredOpenIdConnectProviders(this WebApplicationBuilder builder)
    {
        var section = builder.Configuration.GetSection("Platform:Authentication:OpenIdConnect");
        var providers = new List<ExternalAuthenticationProvider>();
        var schemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var providerSection in section.GetChildren())
        {
            var id = providerSection.Key.Trim();
            if (!ProviderIdPattern().IsMatch(id))
                throw new InvalidOperationException($"OpenID Connect provider key '{id}' must use letters, numbers, and hyphens (maximum 32 characters).");

            var displayName = providerSection["DisplayName"]?.Trim();
            var authority = providerSection["Authority"]?.Trim().TrimEnd('/');
            var clientId = providerSection["ClientId"]?.Trim();
            var clientSecret = providerSection["ClientSecret"];
            if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(authority) ||
                string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
                throw new InvalidOperationException($"OpenID Connect provider '{id}' requires DisplayName, Authority, ClientId, and ClientSecret configuration.");

            if (!Uri.TryCreate(authority, UriKind.Absolute, out var authorityUri) || authorityUri.Scheme != Uri.UriSchemeHttps)
                throw new InvalidOperationException($"OpenID Connect provider '{id}' Authority must be an absolute HTTPS URL.");

            var scheme = $"oidc-{id.ToLowerInvariant()}";
            if (!schemes.Add(scheme))
                throw new InvalidOperationException($"OpenID Connect scheme '{scheme}' is configured more than once.");

            providers.Add(new ExternalAuthenticationProvider(id, scheme, displayName));
            builder.Services.AddAuthentication().AddOpenIdConnect(scheme, displayName, options =>
            {
                options.SignInScheme = IdentityConstants.ExternalScheme;
                options.Authority = authority;
                options.ClientId = clientId;
                options.ClientSecret = clientSecret;
                options.CallbackPath = $"/signin-oidc/{id.ToLowerInvariant()}";
                options.RequireHttpsMetadata = true;
                options.ResponseType = "code";
                options.UsePkce = true;
                options.SaveTokens = false;
                options.GetClaimsFromUserInfoEndpoint = true;
                options.Scope.Clear();
                options.Scope.Add("openid");
                options.Scope.Add("profile");
                options.Scope.Add("email");
                options.Events.OnTokenValidated = context =>
                {
                    var principal = context.Principal;
                    var identity = principal?.Identity as ClaimsIdentity;
                    var issuer = context.SecurityToken.Issuer;
                    var subject = principal?.FindFirst("sub")?.Value ?? principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                    if (identity is null || string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(subject))
                    {
                        context.Fail("The validated OpenID Connect identity did not contain issuer and subject claims.");
                        return Task.CompletedTask;
                    }

                    foreach (var existingIdentifier in identity.FindAll(ClaimTypes.NameIdentifier).ToArray())
                        identity.RemoveClaim(existingIdentifier);
                    var externalKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{issuer}\n{subject}")));
                    identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, externalKey));
                    return Task.CompletedTask;
                };
                options.Events.OnRemoteFailure = context =>
                {
                    context.HandleResponse();
                    context.Response.Redirect("/?authError=external-sign-in-failed");
                    return Task.CompletedTask;
                };
            });
        }

        builder.Services.AddSingleton(new ExternalAuthenticationCatalog(providers));
    }
}
