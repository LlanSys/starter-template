using System.Security.Cryptography;
using System.Text;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using DotNet.Testcontainers.Builders;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Contracts.Implementations.Common.Storage;

namespace ST.Tests.Integration.Shared;

public sealed class BlobObjectStorageTests
{
    [Fact]
    public async Task PrivateBlobStorageRoundTripsAndRefusesPublicContainers()
    {
        var accountKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        await using var azurite = new ContainerBuilder()
            .WithImage("mcr.microsoft.com/azure-storage/azurite:3.35.0")
            .WithEnvironment("AZURITE_ACCOUNTS", $"objecttest:{accountKey}")
            .WithPortBinding(10000, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilInternalTcpPortIsAvailable(10000))
            .Build();

        await azurite.StartAsync();
        var connection = $"DefaultEndpointsProtocol=http;AccountName=objecttest;AccountKey={accountKey};BlobEndpoint=http://{azurite.Hostname}:{azurite.GetMappedPublicPort(10000)}/objecttest;";
        var location = new ObjectStorageLocation("Uploads", ObjectStorageProvider.Azurite, "shared-objects", connection);
        var storage = new BlobObjectStorage(() => ObjectStorageFactory.CreateContainer(location));

        using (var content = new MemoryStream(Encoding.UTF8.GetBytes("synthetic object")))
        {
            await storage.SaveAsync("tenant-a/one.txt", content, "text/plain", default);
        }

        var container = new BlobContainerClient(connection, "shared-objects", Pinned());
        Assert.Equal(PublicAccessType.None, (await container.GetAccessPolicyAsync()).Value.BlobPublicAccess);
        var properties = (await container.GetBlobClient("tenant-a/one.txt").GetPropertiesAsync()).Value;
        Assert.Equal("text/plain", properties.ContentType);
        Assert.Equal("no-store", properties.CacheControl);

        await using (var opened = await storage.OpenAsync("tenant-a/one.txt", default))
        {
            Assert.NotNull(opened);
            using var reader = new StreamReader(opened);
            Assert.Equal("synthetic object", await reader.ReadToEndAsync());
        }

        Assert.Null(await storage.OpenAsync("tenant-a/missing.txt", default));
        await storage.DeleteAsync("tenant-a/one.txt", default);
        await storage.DeleteAsync("tenant-a/one.txt", default);
        Assert.Null(await storage.OpenAsync("tenant-a/one.txt", default));

        var publicContainer = new BlobContainerClient(connection, "public-objects", Pinned());
        await publicContainer.CreateAsync(PublicAccessType.Blob);
        var refused = new BlobObjectStorage(() => ObjectStorageFactory.CreateContainer(location with { ContainerName = "public-objects" }));

        using (var content = new MemoryStream([1]))
        {
            await Assert.ThrowsAsync<IOException>(() => refused.SaveAsync("x.bin", content, "application/octet-stream", default));
        }

        Assert.False((await publicContainer.GetBlobClient("x.bin").ExistsAsync()).Value);
    }

    private static BlobClientOptions Pinned()
    {
        // Azurite accepts the service version the storage adapters pin, not the SDK default.
        return new BlobClientOptions(BlobClientOptions.ServiceVersion.V2023_11_03);
    }
}
