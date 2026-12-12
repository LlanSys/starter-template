using Azure.Identity;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Hosting;
using ST.Application.Contracts.Interfaces.Common;
using ST.Infrastructure.Configuration;

namespace ST.Infrastructure.Contracts.Implementations.Common.Storage;

/// <summary>
/// Creates the <see cref="IObjectStorage"/> for a configured location: a private local folder for development,
/// Azurite through a connection string, or Azure Blob through managed identity.
/// </summary>
internal sealed class ObjectStorageFactory(IHostEnvironment environment)
{
    public IObjectStorage Create(ObjectStorageLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);

        switch (location.Provider)
        {
            case ObjectStorageProvider.Local:
                if (string.IsNullOrWhiteSpace(location.LocalRootPath))
                {
                    throw new IOException($"Configure {location.Name}:LocalRootPath for Local object storage.");
                }

                var root = Path.IsPathRooted(location.LocalRootPath)
                    ? location.LocalRootPath
                    : Path.Combine(environment.ContentRootPath, location.LocalRootPath);

                return new LocalObjectStorage(Path.Combine(root, location.ContainerName));
            case ObjectStorageProvider.Azurite:
            case ObjectStorageProvider.AzureBlob:
                return new BlobObjectStorage(() => CreateContainer(location));
            default:
                throw new InvalidOperationException($"{location.Name}:Provider '{location.Provider}' is not supported.");
        }
    }

    /// <summary>
    /// Creates the blob container client for an Azurite or Azure Blob location. Missing settings throw an
    /// <see cref="IOException"/> so background processors treat them as an unavailable dependency.
    /// </summary>
    public static BlobContainerClient CreateContainer(ObjectStorageLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        var options = new BlobClientOptions(BlobClientOptions.ServiceVersion.V2023_11_03);
        options.Retry.MaxRetries = 2;
        options.Retry.NetworkTimeout = location.NetworkTimeout;

        return location.Provider switch
        {
            ObjectStorageProvider.Azurite when !string.IsNullOrWhiteSpace(location.ConnectionString)
                && !string.IsNullOrWhiteSpace(location.ContainerName) =>
                new BlobContainerClient(location.ConnectionString, location.ContainerName, options),
            ObjectStorageProvider.AzureBlob when Uri.TryCreate(location.ContainerUri, UriKind.Absolute, out var containerUri) =>
                new BlobContainerClient(containerUri, new DefaultAzureCredential(), options),
            _ => throw new IOException(
                $"Configure {location.Name}:ConnectionString and ContainerName for Azurite or {location.Name}:ContainerUri for AzureBlob.")
        };
    }

    public static bool TryParseProvider(string? value, out ObjectStorageProvider provider)
    {
        return Enum.TryParse(value, ignoreCase: true, out provider) && Enum.IsDefined(provider);
    }
}
