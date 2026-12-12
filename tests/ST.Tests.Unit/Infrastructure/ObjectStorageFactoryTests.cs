using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Contracts.Implementations.Common.Storage;
using ST.Infrastructure.Features.ControlPlane.Kyc.Storage;

namespace ST.Tests.Unit.Infrastructure;

public sealed class ObjectStorageFactoryTests : IDisposable
{
    private readonly string _contentRoot = Path.Combine(Path.GetTempPath(), $"st-object-factory-{Guid.CreateVersion7():N}");

    [Fact]
    public async Task LocalStoresKeepEachContainerInItsOwnFolderUnderTheContentRoot()
    {
        var environment = Substitute.For<IHostEnvironment>();
        environment.ContentRootPath.Returns(_contentRoot);
        var factory = new ObjectStorageFactory(environment);
        var location = new ObjectStorageLocation("Uploads", ObjectStorageProvider.Local, "scripts", LocalRootPath: "private-files");

        var storage = factory.Create(location);
        using (var content = new MemoryStream([1, 2]))
        {
            await storage.SaveAsync("a/b.bin", content, "application/octet-stream", default);
        }

        Assert.True(File.Exists(Path.Combine(_contentRoot, "private-files", "scripts", "a", "b.bin")));
    }

    [Fact]
    public void LocalStoresRequireARootPath()
    {
        var factory = new ObjectStorageFactory(Substitute.For<IHostEnvironment>());
        var exception = Assert.Throws<IOException>(() =>
            factory.Create(new ObjectStorageLocation("Uploads", ObjectStorageProvider.Local, "scripts")));
        Assert.Contains("Uploads:LocalRootPath", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Azurite", null, null)]
    [InlineData("AzureBlob", null, null)]
    [InlineData("AzureBlob", null, "not-a-uri")]
    [InlineData("Local", "UseDevelopmentStorage=true", null)]
    public void BlobContainersRequireTheirProvidersSettings(string provider, string? connectionString, string? containerUri)
    {
        var location = new ObjectStorageLocation("Uploads", Enum.Parse<ObjectStorageProvider>(provider), "files",
            connectionString, containerUri);
        var exception = Assert.Throws<IOException>(() => ObjectStorageFactory.CreateContainer(location));
        Assert.DoesNotContain("UseDevelopmentStorage", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BlobContainersUseTheConfiguredContainer()
    {
        var azurite = ObjectStorageFactory.CreateContainer(new ObjectStorageLocation("Uploads", ObjectStorageProvider.Azurite,
            "files", ConnectionString: "UseDevelopmentStorage=true"));
        Assert.Equal("files", azurite.Name);

        var azure = ObjectStorageFactory.CreateContainer(new ObjectStorageLocation("Uploads", ObjectStorageProvider.AzureBlob,
            "ignored", ContainerUri: "https://example.blob.core.windows.net/files"));
        Assert.Equal("files", azure.Name);
    }

    [Theory]
    [InlineData("local", "Local")]
    [InlineData("Azurite", "Azurite")]
    [InlineData("AZUREBLOB", "AzureBlob")]
    [InlineData("S3", null)]
    [InlineData("0", null)]
    [InlineData(null, null)]
    public void ProvidersParseOnlyDefinedNames(string? value, string? expected)
    {
        var parsed = ObjectStorageFactory.TryParseProvider(value, out var provider);

        Assert.Equal(expected is not null, parsed);

        if (parsed)
        {
            Assert.Equal(expected, provider.ToString());
        }
    }

    [Theory]
    [InlineData("Local")]
    [InlineData("S3")]
    public void KycDocumentsRefuseProvidersWithoutBlobLifecycleSupport(string provider)
    {
        Assert.Throws<IOException>(() => BlobKycDocumentStorage.Location(new KycDocumentStorageSettings { Provider = provider }));
    }

    [Fact]
    public void KycDocumentsKeepTheirContainerAndShortNetworkTimeout()
    {
        var location = BlobKycDocumentStorage.Location(new KycDocumentStorageSettings
        {
            Provider = "AzureBlob",
            ContainerUri = "https://example.blob.core.windows.net/kyc-documents"
        });

        Assert.Equal(ObjectStorageProvider.AzureBlob, location.Provider);
        Assert.Equal("kyc-documents", location.ContainerName);
        Assert.Equal(TimeSpan.FromSeconds(10), location.NetworkTimeout);
    }

    public void Dispose()
    {
        if (Directory.Exists(_contentRoot))
        {
            Directory.Delete(_contentRoot, recursive: true);
        }
    }
}
