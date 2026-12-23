using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace Audorix.Platform.Api.Modules;

/// <summary>Stores an activated JWS beside the configured protected Data Protection key ring.</summary>
public sealed class PlatformLicenseDocumentStore : IPlatformLicenseDocumentStore
{
    private const string ProtectorPurpose = "Audorix.Platform.Licensing.SignedDocument.v1";
    private const int MaximumDocumentCharacters = 96 * 1024;
    private const int MaximumProtectedFileBytes = 256 * 1024;
    private readonly string _documentPath;
    private readonly IDataProtector _protector;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public PlatformLicenseDocumentStore(IDataProtectionProvider protection, IConfiguration configuration,
        IHostEnvironment environment)
    {
        var keyDirectory = configuration["Platform:Security:DataProtectionKeyDirectory"];
        if (string.IsNullOrWhiteSpace(keyDirectory))
        {
            if (!environment.IsDevelopment())
                throw new InvalidOperationException("Configure Platform:Security:DataProtectionKeyDirectory before storing a Pro license.");
            keyDirectory = Path.Combine(environment.ContentRootPath, "App_Data", "data-protection-keys");
        }

        var configuredPath = configuration["Platform:Security:LicenseDocumentPath"];
        _documentPath = Path.GetFullPath(string.IsNullOrWhiteSpace(configuredPath)
            ? Path.Combine(keyDirectory, "platform-license.document")
            : configuredPath);
        Directory.CreateDirectory(Path.GetDirectoryName(_documentPath)!);
        _protector = protection.CreateProtector(ProtectorPurpose);
    }

    public async ValueTask<string?> ReadSignedLicenseAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_documentPath)) return null;
        var info = new FileInfo(_documentPath);
        if (info.Length > MaximumProtectedFileBytes)
            throw new InvalidDataException("Stored license document exceeds the configured size limit.");
        var protectedValue = await File.ReadAllTextAsync(_documentPath, Encoding.UTF8, cancellationToken);
        var document = _protector.Unprotect(protectedValue);
        if (document.Length > MaximumDocumentCharacters)
            throw new InvalidDataException("Stored license document exceeds the configured size limit.");
        return document;
    }

    public async ValueTask ReplaceAsync(string signedDocument, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signedDocument);
        if (signedDocument.Length > MaximumDocumentCharacters)
            throw new ArgumentOutOfRangeException(nameof(signedDocument), "License document exceeds the configured size limit.");

        var protectedValue = _protector.Protect(signedDocument);
        var temporaryPath = _documentPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await File.WriteAllTextAsync(temporaryPath, protectedValue, Encoding.UTF8, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, _documentPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            _writeLock.Release();
        }
    }

    public async ValueTask ClearAsync(CancellationToken cancellationToken)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(_documentPath)) File.Delete(_documentPath);
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
