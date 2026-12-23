using System.Net.Http.Json;
using System.Text.Json;

namespace Audorix.Platform.Api.Modules;

public sealed record PlatformLicenseActivationProviderRequest(string ActivationCode, string ProductId, string InstallationId);
public sealed record PlatformLicenseActivationProviderResponse(string SignedLicense);

/// <summary>
/// Sends the standard activation exchange to a product-configured HTTPS licensing endpoint.
/// Activation codes and signed documents are never logged by this adapter.
/// </summary>
public sealed class HttpPlatformLicenseActivationTransport(HttpClient httpClient, IConfiguration configuration)
    : IPlatformLicenseActivationTransport
{
    private const int MaximumResponseBytes = 160 * 1024;
    private const int MaximumSignedLicenseCharacters = 96 * 1024;

    public async ValueTask<string> ActivateAsync(PlatformLicenseActivationExchange request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var endpointText = configuration["Licensing:ActivationEndpoint"];
        if (!Uri.TryCreate(endpointText, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(endpoint.UserInfo) ||
            !string.IsNullOrEmpty(endpoint.Fragment))
            throw new InvalidOperationException("A valid HTTPS Licensing:ActivationEndpoint is required.");

        using var providerRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(new PlatformLicenseActivationProviderRequest(
                request.ActivationCode, request.ProductId, request.InstallationId))
        };
        using var response = await httpClient.SendAsync(providerRequest, HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Licensing service returned HTTP {(int)response.StatusCode}.",
                null, response.StatusCode);
        if (response.Content.Headers.ContentLength is > MaximumResponseBytes)
            throw new InvalidDataException("Licensing response exceeds the allowed size.");
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (!string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(mediaType, "application/vnd.audorix.license+json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Licensing service returned an unsupported content type.");

        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var read = await source.ReadAsync(chunk, cancellationToken);
            if (read == 0) break;
            if (buffer.Length + read > MaximumResponseBytes)
                throw new InvalidDataException("Licensing response exceeds the allowed size.");
            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }

        var providerResponse = JsonSerializer.Deserialize<PlatformLicenseActivationProviderResponse>(buffer.ToArray(),
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { MaxDepth = 8 });
        if (string.IsNullOrWhiteSpace(providerResponse?.SignedLicense) ||
            providerResponse.SignedLicense.Length > MaximumSignedLicenseCharacters)
            throw new InvalidDataException("Licensing service returned an invalid signed license.");
        return providerResponse.SignedLicense;
    }
}
