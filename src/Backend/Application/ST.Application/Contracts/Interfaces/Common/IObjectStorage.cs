namespace ST.Application.Contracts.Interfaces.Common;

/// <summary>
/// Private object storage addressed by opaque keys. Implementations never make objects public; callers serve
/// content through permission-protected API endpoints. A feature declares its own store by deriving a marker
/// interface (for example <c>IKycDocumentStorage</c>) so each store keeps its own container and settings.
/// </summary>
public interface IObjectStorage
{
    /// <summary>Saves or replaces the object stored under <paramref name="key"/>.</summary>
    Task SaveAsync(string key, Stream content, string contentType, CancellationToken cancellationToken);

    /// <summary>Opens the object for reading, or returns null when no object is stored under the key.</summary>
    Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken);

    /// <summary>Deletes the object if it exists. Deleting a missing object succeeds.</summary>
    Task DeleteAsync(string key, CancellationToken cancellationToken);
}
