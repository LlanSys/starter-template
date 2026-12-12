using ST.Infrastructure.Configuration;

namespace ST.Infrastructure.Contracts.Implementations.Common.Storage;

/// <summary>
/// One private object store: its provider and container. A feature builds this from its own settings section and
/// passes it to <see cref="ObjectStorageFactory"/>. <paramref name="Name"/> is the settings section, used in errors.
/// Local stores use <paramref name="LocalRootPath"/> (relative to the content root) with the container as a subfolder.
/// </summary>
internal sealed record ObjectStorageLocation(
    string Name,
    ObjectStorageProvider Provider,
    string ContainerName,
    string? ConnectionString = null,
    string? ContainerUri = null,
    string? LocalRootPath = null)
{
    public TimeSpan NetworkTimeout { get; init; } = TimeSpan.FromSeconds(30);
}
