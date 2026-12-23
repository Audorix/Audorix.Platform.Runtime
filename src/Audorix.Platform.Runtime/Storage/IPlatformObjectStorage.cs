namespace Audorix.Platform.Api.Storage;

public sealed record StoredObjectWriteResult(long Length, string Sha256);

public interface IPlatformObjectStorage
{
    string ProviderId { get; }
    Task<StoredObjectWriteResult> PutAsync(string objectKey, Stream content, CancellationToken cancellationToken);
    Task<Stream> OpenReadAsync(string objectKey, CancellationToken cancellationToken);
    /// <summary>Deletes an object if present. Implementations must treat a missing key as success so deletion can be retried.</summary>
    Task DeleteAsync(string objectKey, CancellationToken cancellationToken);
    Task<bool> CheckHealthAsync(CancellationToken cancellationToken);
}
