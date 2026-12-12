using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using ST.Application.Contracts.Interfaces.Common;

namespace ST.Infrastructure.Contracts.Implementations.Common.Storage;

/// <summary>
/// Private blob storage (Azurite or Azure Blob). The container is created private on first save and refused if it
/// allows public access. Objects are stored with no-store caching; callers serve them through protected endpoints.
/// </summary>
internal sealed class BlobObjectStorage(Func<BlobContainerClient> factory) : IObjectStorage
{
    private readonly Lazy<BlobContainerClient> _container = new(factory);
    private bool _verifiedPrivate;

    public async Task SaveAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(content);
        var container = _container.Value;

        if (!_verifiedPrivate)
        {
            await container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken).ConfigureAwait(false);
            var access = await container.GetAccessPolicyAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

            if (access.Value.BlobPublicAccess != PublicAccessType.None)
            {
                throw new IOException("Object storage must be private.");
            }

            _verifiedPrivate = true;
        }

        await container.GetBlobClient(key).UploadAsync(content, new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = contentType, CacheControl = "no-store" }
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        try
        {
            var response = await _container.Value.GetBlobClient(key)
                .DownloadStreamingAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

            return response.Value.Content;
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        await _container.Value.GetBlobClient(key)
            .DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
