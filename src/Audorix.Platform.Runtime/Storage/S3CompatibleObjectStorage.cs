using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Audorix.Platform.Api.Storage;

/// <summary>Stores managed objects in an S3-compatible bucket using AWS Signature Version 4.</summary>
public sealed class S3CompatibleObjectStorage : IPlatformObjectStorage, IDisposable
{
    private const int BufferSize = 64 * 1024;
    private readonly HttpClient _httpClient;
    private readonly Uri _endpoint;
    private readonly string _bucket;
    private readonly string _region;
    private readonly string _accessKey;
    private readonly string _secretKey;
    private readonly string _prefix;
    private readonly long _maximumObjectBytes;

    public S3CompatibleObjectStorage(IConfiguration configuration, IHostEnvironment environment)
    {
        var section = configuration.GetSection("Platform:Storage:S3");
        if (!Uri.TryCreate(section["Endpoint"], UriKind.Absolute, out var endpoint) ||
            (endpoint.Scheme != Uri.UriSchemeHttps && !(environment.IsDevelopment() && endpoint.IsLoopback && endpoint.Scheme == Uri.UriSchemeHttp)) ||
            !string.IsNullOrEmpty(endpoint.UserInfo) || !string.IsNullOrEmpty(endpoint.Query) || !string.IsNullOrEmpty(endpoint.Fragment))
            throw new InvalidOperationException("Platform:Storage:S3:Endpoint must be an HTTPS endpoint (HTTP loopback is allowed in Development). ");

        _bucket = section["Bucket"]?.Trim() ?? "";
        if (!Regex.IsMatch(_bucket, "^[a-z0-9][a-z0-9.-]{1,61}[a-z0-9]$", RegexOptions.CultureInvariant) || _bucket.Contains("..", StringComparison.Ordinal))
            throw new InvalidOperationException("Platform:Storage:S3:Bucket must be a valid DNS-style bucket name.");
        _region = section["Region"]?.Trim() ?? "";
        _accessKey = section["AccessKey"] ?? "";
        _secretKey = section["SecretKey"] ?? "";
        if (_region.Length is < 1 or > 100 || _accessKey.Length is < 1 or > 256 || _secretKey.Length is < 1 or > 512)
            throw new InvalidOperationException("Configure Platform:Storage:S3:Region, AccessKey, and SecretKey through the host configuration or secret store.");

        _prefix = string.Join('/', (section["KeyPrefix"] ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries));
        if (_prefix.Length > 300 || _prefix.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(segment => !Regex.IsMatch(segment, "^[A-Za-z0-9._-]+$", RegexOptions.CultureInvariant) || segment is "." or ".."))
            throw new InvalidOperationException("Platform:Storage:S3:KeyPrefix contains an invalid path segment.");

        _maximumObjectBytes = long.TryParse(configuration["Platform:Storage:MaximumObjectBytes"], out var configuredLimit)
            ? Math.Clamp(configuredLimit, 1, 1_073_741_824)
            : 104_857_600;
        _endpoint = new Uri(endpoint.AbsoluteUri.TrimEnd('/') + "/", UriKind.Absolute);
        _httpClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
    }

    public string ProviderId => "s3-compatible";
    public void Dispose() => _httpClient.Dispose();

    public async Task<StoredObjectWriteResult> PutAsync(string objectKey, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!content.CanRead) throw new ArgumentException("The object stream must be readable.", nameof(content));
        var key = ResolveKey(objectKey);
        var temporaryPath = Path.Combine(Path.GetTempPath(), $"audorix-s3-{Guid.NewGuid():N}.tmp");
        long length = 0;
        string payloadHash;
        try
        {
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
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
                payloadHash = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            }

            using var request = CreateSignedRequest(HttpMethod.Put, key, payloadHash);
            await using var input = new FileStream(temporaryPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
            request.Content = new StreamContent(input, BufferSize);
            request.Content.Headers.ContentLength = length;
            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            await EnsureSuccessAsync(response, cancellationToken);
            return new StoredObjectWriteResult(length, payloadHash);
        }
        finally
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); } catch { }
        }
    }

    public async Task<Stream> OpenReadAsync(string objectKey, CancellationToken cancellationToken)
    {
        using var request = CreateSignedRequest(HttpMethod.Get, ResolveKey(objectKey), EmptySha256);
        var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        try
        {
            await EnsureSuccessAsync(response, cancellationToken);
            return new ResponseOwnedStream(await response.Content.ReadAsStreamAsync(cancellationToken), response);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    public async Task DeleteAsync(string objectKey, CancellationToken cancellationToken)
    {
        using var request = CreateSignedRequest(HttpMethod.Delete, ResolveKey(objectKey), EmptySha256);
        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return;
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<bool> CheckHealthAsync(CancellationToken cancellationToken)
    {
        var key = ResolveKey($"health/{Guid.NewGuid():N}");
        try
        {
            using (var put = CreateSignedRequest(HttpMethod.Put, key, EmptySha256))
            using (var response = await _httpClient.SendAsync(put, cancellationToken))
                await EnsureSuccessAsync(response, cancellationToken);
            await DeleteAsync(key, cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch { return false; }
    }

    private HttpRequestMessage CreateSignedRequest(HttpMethod method, string key, string payloadHash)
    {
        var escapedBucket = Uri.EscapeDataString(_bucket);
        var escapedKey = string.Join('/', key.Split('/').Select(Uri.EscapeDataString));
        var relativePath = $"{escapedBucket}/{escapedKey}";
        var requestUri = new Uri(_endpoint, relativePath);
        var now = DateTimeOffset.UtcNow;
        var amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        var date = now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        var host = requestUri.IsDefaultPort ? requestUri.IdnHost.ToLowerInvariant() : $"{requestUri.IdnHost.ToLowerInvariant()}:{requestUri.Port}";
        var canonicalUri = requestUri.GetComponents(UriComponents.Path, UriFormat.UriEscaped);
        canonicalUri = "/" + canonicalUri.TrimStart('/');
        var canonicalHeaders = $"host:{host}\nx-amz-content-sha256:{payloadHash}\nx-amz-date:{amzDate}\n";
        const string signedHeaders = "host;x-amz-content-sha256;x-amz-date";
        var canonicalRequest = $"{method.Method}\n{canonicalUri}\n\n{canonicalHeaders}\n{signedHeaders}\n{payloadHash}";
        var scope = $"{date}/{_region}/s3/aws4_request";
        var stringToSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{scope}\n{HashHex(canonicalRequest)}";
        var signingKey = DeriveSigningKey(_secretKey, date, _region);
        var signature = Convert.ToHexString(HMACSHA256.HashData(signingKey, Encoding.UTF8.GetBytes(stringToSign))).ToLowerInvariant();

        var request = new HttpRequestMessage(method, requestUri);
        request.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        request.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);
        request.Headers.TryAddWithoutValidation("Authorization", $"AWS4-HMAC-SHA256 Credential={_accessKey}/{scope}, SignedHeaders={signedHeaders}, Signature={signature}");
        return request;
    }

    private string ResolveKey(string objectKey)
    {
        if (string.IsNullOrWhiteSpace(objectKey) || objectKey.Length > 500 || objectKey.Contains('\\'))
            throw new ArgumentException("Object key is invalid.", nameof(objectKey));
        var segments = objectKey.Split('/');
        if (segments.Any(segment => segment.Length == 0 || segment is "." or ".." ||
                                    !Regex.IsMatch(segment, "^[A-Za-z0-9._-]+$", RegexOptions.CultureInvariant)))
            throw new ArgumentException("Object key contains an invalid path segment.", nameof(objectKey));
        return string.IsNullOrEmpty(_prefix) ? objectKey : $"{_prefix}/{objectKey}";
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;
        var status = (int)response.StatusCode;
        await using var bodyStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[4096];
        var read = await bodyStream.ReadAsync(buffer, cancellationToken);
        var body = Encoding.UTF8.GetString(buffer, 0, read);
        var providerCode = System.Text.RegularExpressions.Regex.Match(body, "<Code>([^<]{1,80})</Code>", RegexOptions.CultureInvariant).Groups[1].Value;
        throw new HttpRequestException(string.IsNullOrEmpty(providerCode)
            ? $"S3-compatible storage returned HTTP {status}."
            : $"S3-compatible storage returned HTTP {status} ({providerCode}).", null, response.StatusCode);
    }

    private static byte[] DeriveSigningKey(string secret, string date, string region)
    {
        var dateKey = HMACSHA256.HashData(Encoding.UTF8.GetBytes("AWS4" + secret), Encoding.UTF8.GetBytes(date));
        var regionKey = HMACSHA256.HashData(dateKey, Encoding.UTF8.GetBytes(region));
        var serviceKey = HMACSHA256.HashData(regionKey, Encoding.UTF8.GetBytes("s3"));
        return HMACSHA256.HashData(serviceKey, Encoding.UTF8.GetBytes("aws4_request"));
    }

    private static string HashHex(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    private static string EmptySha256 { get; } = Convert.ToHexString(SHA256.HashData(Array.Empty<byte>())).ToLowerInvariant();

    private sealed class ResponseOwnedStream(Stream inner, HttpResponseMessage response) : Stream
    {
        protected override void Dispose(bool disposing) { if (disposing) { inner.Dispose(); response.Dispose(); } base.Dispose(disposing); }
        public override async ValueTask DisposeAsync() { await inner.DisposeAsync(); response.Dispose(); GC.SuppressFinalize(this); }
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
