using Audorix.Platform.Api.Authorization;
using Microsoft.Extensions.Logging;

namespace Audorix.Platform.Api.Modules;

/// <summary>Protected local storage for an activated, issuer-signed license document.</summary>
public interface IPlatformLicenseDocumentStore : IPlatformLicenseDocumentSource
{
    /// <summary>Atomically replaces the stored document after the caller validates its signature and identity.</summary>
    ValueTask ReplaceAsync(string signedDocument, CancellationToken cancellationToken);
    ValueTask ClearAsync(CancellationToken cancellationToken);
}

public sealed record PlatformLicenseActivationExchange(string ActivationCode, string ProductId, string InstallationId);

/// <summary>Provider-specific online exchange. Implementations must use HTTPS and never log activation codes or signed documents.</summary>
public interface IPlatformLicenseActivationTransport
{
    ValueTask<string> ActivateAsync(PlatformLicenseActivationExchange request, CancellationToken cancellationToken);
}

public sealed record PlatformLicenseOperationResult(bool Succeeded, string? ReasonCode, string? LicenseId,
    IReadOnlyList<string> EntitlementIds, DateTimeOffset? UpdatesThroughUtc, bool AuditRecorded);

/// <summary>Serializes activation exchanges within one host process.</summary>
public sealed class PlatformLicenseActivationGate
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public async ValueTask EnterAsync(CancellationToken cancellationToken) =>
        await _semaphore.WaitAsync(cancellationToken);
    public void Exit() => _semaphore.Release();
}

/// <summary>
/// Coordinates online activation and deactivation without coupling Runtime to a vendor licensing portal.
/// The returned license is verified and identity-bound before protected storage is changed.
/// </summary>
public sealed class PlatformLicenseActivationService(
    IPlatformLicenseActivationTransport transport,
    IPlatformLicenseDocumentStore store,
    IPlatformLicenseDocumentVerifier verifier,
    PlatformLicenseVerificationOptions identity,
    IPlatformAuditWriter auditWriter,
    PlatformLicenseActivationGate activationGate,
    ILogger<PlatformLicenseActivationService> logger)
{
    public async ValueTask<PlatformLicenseOperationResult> ActivateAsync(string activationCode, Guid actorUserId,
        CancellationToken cancellationToken)
    {
        if (actorUserId == Guid.Empty || string.IsNullOrWhiteSpace(activationCode) || activationCode.Length > 512 ||
            activationCode.Any(char.IsControl))
            return Failure(PlatformEntitlementDenialReason.Invalid);

        await activationGate.EnterAsync(cancellationToken);
        try
        {
            string signedDocument;
            try
            {
                signedDocument = await transport.ActivateAsync(
                    new PlatformLicenseActivationExchange(activationCode, identity.ProductId, identity.InstallationId),
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogWarning("Online license activation failed with {FailureType}.", exception.GetType().Name);
                return Failure(PlatformEntitlementDenialReason.ValidationUnavailable);
            }

            var validation = await verifier.ValidateAsync(signedDocument, cancellationToken);
            if (!validation.IsValid) return Failure(validation.DenialReason ?? PlatformEntitlementDenialReason.Invalid);
            var claims = validation.Claims!;

            try
            {
                await store.ReplaceAsync(signedDocument, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogError("Validated license activation could not be committed ({FailureType}).", exception.GetType().Name);
                return Failure(PlatformEntitlementDenialReason.ValidationUnavailable);
            }

            var auditRecorded = false;
            try
            {
                await auditWriter.WriteAsync(actorUserId, null, "platform.license.activated", "license", claims.LicenseId,
                    new { entitlementIds = claims.Entitlements.Select(item => item.EntitlementId).Order(StringComparer.Ordinal).ToArray(),
                        claims.UpdatesThroughUtc }, cancellationToken);
                auditRecorded = true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning("License activation was committed, but its audit write was canceled.");
            }
            catch (Exception exception)
            {
                logger.LogError("License activation was committed, but audit writing failed ({FailureType}).", exception.GetType().Name);
            }
            return Success(claims, auditRecorded);
        }
        finally
        {
            activationGate.Exit();
        }
    }

    private static PlatformLicenseOperationResult Success(PlatformSignedLicenseClaims claims, bool auditRecorded) =>
        new(true, null, claims.LicenseId,
            claims.Entitlements.Select(item => item.EntitlementId).Order(StringComparer.Ordinal).ToArray(),
            claims.UpdatesThroughUtc, auditRecorded);

    private static PlatformLicenseOperationResult Failure(PlatformEntitlementDenialReason reason) =>
        new(false, reason.ToString(), null, [], null, false);
}
