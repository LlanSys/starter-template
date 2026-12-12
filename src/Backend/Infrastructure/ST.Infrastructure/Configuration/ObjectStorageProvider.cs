namespace ST.Infrastructure.Configuration;

/// <summary>Where an <c>IObjectStorage</c> keeps its objects.</summary>
internal enum ObjectStorageProvider
{
    /// <summary>A private folder on the local disk, for development only. Never served by the web host.</summary>
    Local = 1,

    /// <summary>The Azurite emulator, reached through a connection string.</summary>
    Azurite = 2,

    /// <summary>Azure Blob Storage, reached through a container URI and managed identity.</summary>
    AzureBlob = 3
}
