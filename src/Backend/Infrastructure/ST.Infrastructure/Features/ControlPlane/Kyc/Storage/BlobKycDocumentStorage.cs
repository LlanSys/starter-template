using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Microsoft.Extensions.Options;
using ST.Application.Features.ControlPlane.Kyc.Contracts;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Contracts.Implementations.Common.Storage;

namespace ST.Infrastructure.Features.ControlPlane.Kyc.Storage;

/// <summary>
/// KYC originals in a private blob container. Save, open and delete use the shared <see cref="BlobObjectStorage"/>;
/// erasure, version purge and orphan listing need blob versions and the separate erasure ledger, so KYC storage
/// supports Azurite and Azure Blob only.
/// </summary>
internal sealed class BlobKycDocumentStorage : IKycDocumentStorage, IKycEvidenceLifecycleStorage
{
    private readonly IOptions<KycDocumentStorageSettings> _configuration;
    private readonly Lazy<BlobContainerClient> _container;
    private readonly Lazy<BlobContainerClient> _ledger;
    private readonly BlobObjectStorage _objects;

    public BlobKycDocumentStorage(IOptions<KycDocumentStorageSettings> configuration)
    {
        _configuration = configuration;
        _container = new(() => ObjectStorageFactory.CreateContainer(Location(configuration.Value)));
        _ledger = new(() => CreateLedger(configuration.Value));
        _objects = new BlobObjectStorage(() => _container.Value);
    }

    public async Task<bool> IsErasureRecordedAsync(string key, CancellationToken cancellationToken)
    {
        return (await _ledger.Value.GetBlobClient(key).ExistsAsync(cancellationToken).ConfigureAwait(false)).Value;
    }

    public async Task RecordErasureAsync(string key, CancellationToken cancellationToken)
    {
        await _ledger.Value.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken).ConfigureAwait(false);
        var access = await _ledger.Value.GetAccessPolicyAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        if (access.Value.BlobPublicAccess != PublicAccessType.None)
        {
            throw new IOException("The erasure ledger must be private.");
        }
        // Only opaque storage identity is retained. An immutable create is idempotent across retries.
        try
        {
            await _ledger.Value.GetBlobClient(key).UploadAsync(BinaryData.FromString("erasure-committed-v1"), overwrite: false, cancellationToken).ConfigureAwait(false);
        }
        catch (RequestFailedException exception) when (exception.Status == 409 && exception.ErrorCode == "BlobAlreadyExists")
        {
            // A previous attempt committed the same erasure intent.
        }
    }

    public async Task<bool> PurgeAsync(string key, CancellationToken cancellationToken)
    {
        var states = BlobStates.Snapshots | BlobStates.Deleted;

        if (Location(_configuration.Value).Provider == ObjectStorageProvider.AzureBlob)
        {
            states |= BlobStates.Version | BlobStates.DeletedWithVersions;
        }

        await _container.Value.GetBlobClient(key).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken).ConfigureAwait(false);

        await foreach (var item in _container.Value.GetBlobsAsync(traits: BlobTraits.None, states: states, prefix: key, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            if (item.Name != key || item.Deleted)
            {
                continue;
            }

            var blob = _container.Value.GetBlobClient(key);

            if (!string.IsNullOrEmpty(item.VersionId))
            {
                blob = blob.WithVersion(item.VersionId);
            }
            else if (!string.IsNullOrEmpty(item.Snapshot))
            {
                blob = blob.WithSnapshot(item.Snapshot);
            }

            var snapshots = string.IsNullOrEmpty(item.Snapshot) && string.IsNullOrEmpty(item.VersionId)
                ? DeleteSnapshotsOption.IncludeSnapshots : DeleteSnapshotsOption.None;

            await blob.DeleteIfExistsAsync(snapshots, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        await _container.Value.GetBlobClient(key).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken).ConfigureAwait(false);

        await foreach (var item in _container.Value.GetBlobsAsync(traits: BlobTraits.None, states: states, prefix: key, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            if (item.Name == key)
            {
                return false; // Includes soft-deleted versions awaiting provider expiry.
            }
        }
        return true;
    }

    public async Task<KycStoragePage> ListAsync(string? cursor, CancellationToken cancellationToken)
    {
        if (!(await _container.Value.ExistsAsync(cancellationToken).ConfigureAwait(false)).Value)
        {
            return new KycStoragePage([], null);
        }

        await foreach (var page in _container.Value.GetBlobsAsync(traits: BlobTraits.None, states: BlobStates.None,
            prefix: "kyc/", cancellationToken: cancellationToken).AsPages(cursor, pageSizeHint: 100).ConfigureAwait(false))
        {
            return new KycStoragePage(page.Values.Where(x => x.Properties.LastModified.HasValue)
                .Select(x => new KycStoredObject(x.Name, x.Properties.LastModified!.Value)).ToArray(), page.ContinuationToken);
        }
        return new KycStoragePage([], null);
    }

    private static BlobContainerClient CreateLedger(KycDocumentStorageSettings settings)
    {
        var originals = ObjectStorageFactory.CreateContainer(Location(settings));
        return originals.GetParentBlobServiceClient().GetBlobContainerClient(settings.ErasureLedgerContainerName);
    }

    public Task SaveAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        return _objects.SaveAsync(key, content, contentType, cancellationToken);
    }

    public Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken)
    {
        return _objects.OpenAsync(key, cancellationToken);
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        return _objects.DeleteAsync(key, cancellationToken);
    }

    internal static ObjectStorageLocation Location(KycDocumentStorageSettings settings)
    {
        if (!ObjectStorageFactory.TryParseProvider(settings.Provider, out var provider) || provider == ObjectStorageProvider.Local)
        {
            throw new IOException("Configure KycDocuments:Provider as Azurite or AzureBlob.");
        }

        return new ObjectStorageLocation(KycDocumentStorageSettings.SectionName, provider, settings.ContainerName,
            settings.ConnectionString, settings.ContainerUri)
        {
            NetworkTimeout = TimeSpan.FromSeconds(10)
        };
    }
}
