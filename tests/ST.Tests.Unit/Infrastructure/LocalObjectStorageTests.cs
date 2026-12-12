using System.Text;
using ST.Infrastructure.Contracts.Implementations.Common.Storage;

namespace ST.Tests.Unit.Infrastructure;

public sealed class LocalObjectStorageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"st-object-storage-{Guid.CreateVersion7():N}");

    [Fact]
    public async Task SavedObjectsRoundTripAndMissingObjectsAreNull()
    {
        var storage = new LocalObjectStorage(_root);

        using (var content = new MemoryStream(Encoding.UTF8.GetBytes("synthetic file")))
        {
            await storage.SaveAsync("tenant-a/files/one.txt", content, "text/plain", default);
        }

        await using (var opened = await storage.OpenAsync("tenant-a/files/one.txt", default))
        {
            Assert.NotNull(opened);
            using var reader = new StreamReader(opened);
            Assert.Equal("synthetic file", await reader.ReadToEndAsync());
        }

        Assert.Null(await storage.OpenAsync("tenant-a/files/missing.txt", default));
        Assert.Empty(Directory.GetFiles(_root, "*.partial", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task SavingAgainReplacesTheObjectAndDeleteIsIdempotent()
    {
        var storage = new LocalObjectStorage(_root);

        using (var first = new MemoryStream([1, 2, 3]))
        {
            await storage.SaveAsync("key.bin", first, "application/octet-stream", default);
        }

        using (var second = new MemoryStream([4]))
        {
            await storage.SaveAsync("key.bin", second, "application/octet-stream", default);
        }

        await using (var opened = await storage.OpenAsync("key.bin", default))
        {
            Assert.NotNull(opened);
            Assert.Equal(1, opened.Length);
        }

        await storage.DeleteAsync("key.bin", default);
        await storage.DeleteAsync("key.bin", default);
        Assert.Null(await storage.OpenAsync("key.bin", default));
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("a/../../outside.txt")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("pending.partial")]
    public async Task KeysOutsideTheRootAreRefused(string key)
    {
        var storage = new LocalObjectStorage(_root);
        using var content = new MemoryStream([1]);
        await Assert.ThrowsAsync<IOException>(() => storage.SaveAsync(key, content, "application/octet-stream", default));
        await Assert.ThrowsAsync<IOException>(() => storage.OpenAsync(key, default));
        await Assert.ThrowsAsync<IOException>(() => storage.DeleteAsync(key, default));
    }

    [Fact]
    public async Task RootedKeysAreRefused()
    {
        var storage = new LocalObjectStorage(_root);
        await Assert.ThrowsAsync<IOException>(() => storage.OpenAsync(Path.Combine(Path.GetTempPath(), "x.txt"), default));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
