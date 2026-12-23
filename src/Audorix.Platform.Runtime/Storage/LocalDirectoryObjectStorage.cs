using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Audorix.Platform.Api.Storage;

public sealed class LocalDirectoryObjectStorage : IPlatformObjectStorage
{
    private const int BufferSize = 64 * 1024;
    private readonly string _rootPath;
    private readonly long _maximumObjectBytes;

    public LocalDirectoryObjectStorage(IConfiguration configuration, IHostEnvironment environment)
    {
        var configuredPath = configuration["Platform:Storage:Local:RootPath"];
        if (!environment.IsDevelopment() && string.IsNullOrWhiteSpace(configuredPath))
            throw new InvalidOperationException("Configure Platform:Storage:Local:RootPath to a persistent volume outside Development.");

        var root = string.IsNullOrWhiteSpace(configuredPath)
            ? Path.Combine(environment.ContentRootPath, "App_Data", "objects")
            : configuredPath;
        _rootPath = Path.GetFullPath(Path.IsPathRooted(root) ? root : Path.Combine(environment.ContentRootPath, root));
        _maximumObjectBytes = long.TryParse(configuration["Platform:Storage:MaximumObjectBytes"], out var configuredLimit)
            ? Math.Clamp(configuredLimit, 1, 1_073_741_824)
            : 104_857_600;
        Directory.CreateDirectory(_rootPath);
    }

    public string ProviderId => "local-directory";

    public async Task<StoredObjectWriteResult> PutAsync(string objectKey, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!content.CanRead) throw new ArgumentException("The object stream must be readable.", nameof(content));
        var destination = ResolvePath(objectKey);
        var directory = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".{Guid.NewGuid():N}.partial");
        long length = 0;

        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var buffer = new byte[BufferSize];
                while (true)
                {
                    var read = await content.ReadAsync(buffer, cancellationToken);
                    if (read == 0) break;
                    length += read;
                    if (length > _maximumObjectBytes) throw new InvalidOperationException("Object exceeds the configured storage size limit.");
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }
                await output.FlushAsync(cancellationToken);
            }

            File.Move(temporaryPath, destination, overwrite: false);
            return new StoredObjectWriteResult(length, Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant());
        }
        catch
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            throw;
        }
    }

    public Task<Stream> OpenReadAsync(string objectKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Stream stream = new FileStream(ResolvePath(objectKey), FileMode.Open, FileAccess.Read, FileShare.Read,
            BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Task.FromResult(stream);
    }

    public Task DeleteAsync(string objectKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = ResolvePath(objectKey);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }

    public async Task<bool> CheckHealthAsync(CancellationToken cancellationToken)
    {
        var probe = Path.Combine(_rootPath, $".{Guid.NewGuid():N}.health");
        try
        {
            await File.WriteAllTextAsync(probe, "ok", cancellationToken);
            File.Delete(probe);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            if (File.Exists(probe)) File.Delete(probe);
            return false;
        }
    }

    private string ResolvePath(string objectKey)
    {
        if (string.IsNullOrWhiteSpace(objectKey) || objectKey.Length > 500 || objectKey.Contains('\\'))
            throw new ArgumentException("Object key is invalid.", nameof(objectKey));
        var segments = objectKey.Split('/');
        if (segments.Any(segment => segment.Length == 0 || segment is "." or ".." ||
                                    !Regex.IsMatch(segment, "^[A-Za-z0-9._-]+$", RegexOptions.CultureInvariant)))
            throw new ArgumentException("Object key contains an invalid path segment.", nameof(objectKey));
        return Path.Combine([_rootPath, .. segments]);
    }
}
