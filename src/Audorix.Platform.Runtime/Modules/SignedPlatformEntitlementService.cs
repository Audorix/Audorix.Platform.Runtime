using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace Audorix.Platform.Api.Modules;

public sealed record PlatformLicenseProtectedHeader(
    [property: JsonPropertyName("alg")] string Algorithm,
    [property: JsonPropertyName("kid")] string KeyId,
    [property: JsonPropertyName("typ")] string Type);

public sealed record PlatformSignedLicenseClaims(int FormatVersion, string LicenseId, string ProductId,
    string InstallationId, DateTimeOffset IssuedUtc, DateTimeOffset? LicenseExpiresUtc,
    DateTimeOffset? UpdatesThroughUtc, IReadOnlyList<PlatformLicensedEntitlement> Entitlements);

public sealed record PlatformLicensedEntitlement(string EntitlementId, PlatformEntitlementScope Scope,
    IReadOnlyList<Guid>? TenantIds = null, DateTimeOffset? ExpiresUtc = null,
    IReadOnlyDictionary<string, long>? Limits = null);

public sealed record PlatformLicenseDocumentValidationResult(PlatformSignedLicenseClaims? Claims,
    PlatformEntitlementDenialReason? DenialReason)
{
    public bool IsValid => Claims is not null && DenialReason is null;
    public static PlatformLicenseDocumentValidationResult Deny(PlatformEntitlementDenialReason reason) => new(null, reason);
}

/// <summary>Reads the signed license received from the online activation service.</summary>
public interface IPlatformLicenseDocumentSource
{
    ValueTask<string?> ReadSignedLicenseAsync(CancellationToken cancellationToken);
}

/// <summary>Resolves the trusted public verification key by issuer-controlled key ID.</summary>
public interface IPlatformLicensePublicKeyProvider
{
    bool TryGetPublicKeyPem(string keyId, out string publicKeyPem);
}

/// <summary>Validates an activated license document without granting any specific module entitlement.</summary>
public interface IPlatformLicenseDocumentVerifier
{
    ValueTask<PlatformLicenseDocumentValidationResult> ValidateAsync(string? signedDocument,
        CancellationToken cancellationToken);
}

/// <summary>In-memory public-key set that supports issuer key rotation through stable key IDs.</summary>
public sealed class PlatformLicensePublicKeySet(IReadOnlyDictionary<string, string> keysById)
    : IPlatformLicensePublicKeyProvider
{
    public bool TryGetPublicKeyPem(string keyId, out string publicKeyPem) =>
        keysById.TryGetValue(keyId, out publicKeyPem!);
}

/// <summary>Expected product and installation identity used to bind a license to this host.</summary>
public sealed record PlatformLicenseVerificationOptions(string ProductId, string InstallationId);

/// <summary>
/// Verifies an issuer-signed license envelope and maps its grants into the Runtime entitlement contract.
/// The corresponding private signing key must stay in the external licensing service.
/// </summary>
public sealed class SignedPlatformEntitlementService(
    IPlatformLicenseDocumentSource documentSource,
    IPlatformLicensePublicKeyProvider publicKeys,
    PlatformLicenseVerificationOptions options,
    ILogger<SignedPlatformEntitlementService> logger) : IPlatformEntitlementService, IPlatformLicenseDocumentVerifier
{
    private const int MaximumEnvelopeCharacters = 96 * 1024;
    private const int MaximumPayloadBytes = 64 * 1024;
    private const int MaximumEntitlements = 128;
    private const int MaximumTenantIdsPerEntitlement = 10_000;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public async ValueTask<PlatformEntitlementDecision> EvaluateAsync(string entitlementId, Guid? tenantId,
        CancellationToken cancellationToken)
    {
        if (!IsBoundedIdentifier(entitlementId, 120) ||
            !IsBoundedIdentifier(options.ProductId, 120) || !IsBoundedIdentifier(options.InstallationId, 160))
            return PlatformEntitlementDecision.Deny(PlatformEntitlementDenialReason.Invalid);

        string? signedDocument;
        try
        {
            signedDocument = await documentSource.ReadSignedLicenseAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning("License document lookup failed with {FailureType}; entitlement is denied.",
                exception.GetType().Name);
            return PlatformEntitlementDecision.Deny(PlatformEntitlementDenialReason.ValidationUnavailable);
        }

        var validation = await ValidateAsync(signedDocument, cancellationToken);
        if (!validation.IsValid) return PlatformEntitlementDecision.Deny(validation.DenialReason ?? PlatformEntitlementDenialReason.Invalid);
        var claims = validation.Claims!;
        var grant = claims.Entitlements.SingleOrDefault(item =>
            string.Equals(item.EntitlementId, entitlementId, StringComparison.Ordinal));
        if (grant is null)
            return PlatformEntitlementDecision.Deny(PlatformEntitlementDenialReason.NotLicensed);

        var grantExpiry = Earlier(claims.LicenseExpiresUtc, grant.ExpiresUtc);
        if (grantExpiry is { } expiry && expiry <= DateTimeOffset.UtcNow)
            return PlatformEntitlementDecision.Deny(PlatformEntitlementDenialReason.Expired);

        if (grant.Scope == PlatformEntitlementScope.Host)
            return PlatformEntitlementDecision.GrantHost(grantExpiry, grant.Limits);

        if (tenantId is null || grant.TenantIds is null || !grant.TenantIds.Contains(tenantId.Value))
            return PlatformEntitlementDecision.Deny(PlatformEntitlementDenialReason.ScopeMismatch);
        return PlatformEntitlementDecision.GrantTenant(tenantId.Value, grantExpiry, grant.Limits);
    }

    public ValueTask<PlatformLicenseDocumentValidationResult> ValidateAsync(string? signedDocument,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(signedDocument))
            return ValueTask.FromResult(PlatformLicenseDocumentValidationResult.Deny(PlatformEntitlementDenialReason.NotLicensed));
        if (signedDocument.Length > MaximumEnvelopeCharacters ||
            !IsBoundedIdentifier(options.ProductId, 120) || !IsBoundedIdentifier(options.InstallationId, 160))
            return ValueTask.FromResult(PlatformLicenseDocumentValidationResult.Deny(PlatformEntitlementDenialReason.Invalid));

        try
        {
            var segments = signedDocument.Split('.');
            if (segments.Length != 3 || segments.Any(string.IsNullOrWhiteSpace))
                return ValueTask.FromResult(PlatformLicenseDocumentValidationResult.Deny(PlatformEntitlementDenialReason.Invalid));

            var protectedHeaderBytes = DecodeBase64Url(segments[0], 4 * 1024);
            var payloadBytes = DecodeBase64Url(segments[1], MaximumPayloadBytes);
            var signatureBytes = DecodeBase64Url(segments[2], 256);
            using var protectedHeaderJson = JsonDocument.Parse(protectedHeaderBytes, new JsonDocumentOptions { MaxDepth = 8 });
            if (HasDuplicateProperties(protectedHeaderJson.RootElement) || !HasOnlyJwsHeaderFields(protectedHeaderJson.RootElement))
                return ValueTask.FromResult(PlatformLicenseDocumentValidationResult.Deny(PlatformEntitlementDenialReason.Invalid));
            var protectedHeader = JsonSerializer.Deserialize<PlatformLicenseProtectedHeader>(protectedHeaderBytes, JsonOptions);
            if (protectedHeader is null || protectedHeader.Algorithm != "ES256" ||
                protectedHeader.Type != "audorix-license+jws" || !IsBoundedIdentifier(protectedHeader.KeyId, 120))
                return ValueTask.FromResult(PlatformLicenseDocumentValidationResult.Deny(PlatformEntitlementDenialReason.Invalid));

            var signingInput = System.Text.Encoding.ASCII.GetBytes($"{segments[0]}.{segments[1]}");
            if (!publicKeys.TryGetPublicKeyPem(protectedHeader.KeyId, out var publicKeyPem) ||
                !VerifyEs256(publicKeyPem, signingInput, signatureBytes))
                return ValueTask.FromResult(PlatformLicenseDocumentValidationResult.Deny(PlatformEntitlementDenialReason.Invalid));

            using var payloadJson = JsonDocument.Parse(payloadBytes, new JsonDocumentOptions { MaxDepth = 24 });
            if (HasDuplicateProperties(payloadJson.RootElement))
                return ValueTask.FromResult(PlatformLicenseDocumentValidationResult.Deny(PlatformEntitlementDenialReason.Invalid));
            var claims = JsonSerializer.Deserialize<PlatformSignedLicenseClaims>(payloadBytes, JsonOptions);
            if (claims is null || !IsValidClaims(claims))
                return ValueTask.FromResult(PlatformLicenseDocumentValidationResult.Deny(PlatformEntitlementDenialReason.Invalid));
            if (!string.Equals(claims.ProductId, options.ProductId, StringComparison.Ordinal) ||
                !string.Equals(claims.InstallationId, options.InstallationId, StringComparison.Ordinal))
                return ValueTask.FromResult(PlatformLicenseDocumentValidationResult.Deny(PlatformEntitlementDenialReason.ScopeMismatch));

            var now = DateTimeOffset.UtcNow;
            if (claims.IssuedUtc > now.AddMinutes(5))
                return ValueTask.FromResult(PlatformLicenseDocumentValidationResult.Deny(PlatformEntitlementDenialReason.Invalid));
            if (claims.LicenseExpiresUtc is { } licenseExpires && licenseExpires <= now)
                return ValueTask.FromResult(PlatformLicenseDocumentValidationResult.Deny(PlatformEntitlementDenialReason.Expired));

            return ValueTask.FromResult(new PlatformLicenseDocumentValidationResult(claims, null));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning("License document validation failed with {FailureType}; entitlement is denied.",
                exception.GetType().Name);
            return ValueTask.FromResult(PlatformLicenseDocumentValidationResult.Deny(PlatformEntitlementDenialReason.Invalid));
        }
    }

    private static bool IsValidClaims(PlatformSignedLicenseClaims claims)
    {
        if (claims.FormatVersion != 1 || !IsBoundedIdentifier(claims.LicenseId, 120) ||
            !IsBoundedIdentifier(claims.ProductId, 120) || !IsBoundedIdentifier(claims.InstallationId, 160) ||
            claims.IssuedUtc < DateTimeOffset.UnixEpoch ||
            claims.LicenseExpiresUtc is { } licenseExpiry && licenseExpiry <= claims.IssuedUtc ||
            claims.UpdatesThroughUtc is { } updatesThrough && updatesThrough < claims.IssuedUtc ||
            claims.Entitlements is null || claims.Entitlements.Count is < 1 or > MaximumEntitlements ||
            claims.Entitlements.Any(item => item is null))
            return false;

        if (claims.Entitlements.Select(item => item.EntitlementId).Distinct(StringComparer.Ordinal).Count() != claims.Entitlements.Count)
            return false;

        foreach (var entitlement in claims.Entitlements)
        {
            if (!IsBoundedIdentifier(entitlement.EntitlementId, 120) ||
                entitlement.Scope is not (PlatformEntitlementScope.Host or PlatformEntitlementScope.Tenant) ||
                entitlement.ExpiresUtc is { } grantExpiry && grantExpiry <= claims.IssuedUtc)
                return false;
            if (entitlement.Scope == PlatformEntitlementScope.Host && entitlement.TenantIds is { Count: > 0 })
                return false;
            if (entitlement.Scope == PlatformEntitlementScope.Tenant &&
                (entitlement.TenantIds is null || entitlement.TenantIds.Count is < 1 or > MaximumTenantIdsPerEntitlement ||
                 entitlement.TenantIds.Any(id => id == Guid.Empty) || entitlement.TenantIds.Distinct().Count() != entitlement.TenantIds.Count))
                return false;
            if (entitlement.Limits is { } limits &&
                (limits.Count > 64 || limits.Any(item => !IsBoundedIdentifier(item.Key, 80) || item.Value < 0)))
                return false;
        }
        return true;
    }

    private static bool VerifyEs256(string publicKeyPem, byte[] signingInput, byte[] signatureBytes)
    {
        if (string.IsNullOrWhiteSpace(publicKeyPem) || publicKeyPem.Length > 16 * 1024 ||
            !publicKeyPem.StartsWith("-----BEGIN PUBLIC KEY-----", StringComparison.Ordinal) || signatureBytes.Length != 64)
            return false;
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(publicKeyPem);
        return ecdsa.KeySize == 256 && ecdsa.VerifyData(signingInput, signatureBytes,
            HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    private static byte[] DecodeBase64Url(string value, int maximumBytes)
    {
        if (value.Length > ((maximumBytes + 2) / 3) * 4 + 4 || value.Any(character =>
            !(char.IsAsciiLetterOrDigit(character) || character is '-' or '_')))
            throw new FormatException("License data is not bounded base64url.");
        var standard = value.Replace('-', '+').Replace('_', '/');
        standard = standard.PadRight(standard.Length + ((4 - standard.Length % 4) % 4), '=');
        var bytes = Convert.FromBase64String(standard);
        if (bytes.Length > maximumBytes) throw new FormatException("License data exceeds the allowed size.");
        return bytes;
    }

    private static bool HasDuplicateProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
                if (!names.Add(property.Name) || HasDuplicateProperties(property.Value)) return true;
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray())
                if (HasDuplicateProperties(child)) return true;
        }
        return false;
    }

    private static bool HasOnlyJwsHeaderFields(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object && element.EnumerateObject().Count() == 3 &&
        element.EnumerateObject().All(property => property.Name is "alg" or "kid" or "typ");

    private static DateTimeOffset? Earlier(DateTimeOffset? left, DateTimeOffset? right) =>
        left is null ? right : right is null ? left : left.Value <= right.Value ? left : right;

    private static bool IsBoundedIdentifier(string? value, int maximumLength) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximumLength &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-' or ':');
}
