using ST.Infrastructure.Features.ControlPlane.Kyc;

namespace ST.Tests.Unit.Infrastructure;

public sealed class KycPrivateSpoolTests
{
    [Fact]
    public async Task IntegritySpoolRejectsChangedOrOversizedStorageContent()
    {
        using var changed = new MemoryStream([1, 2, 3]);
        Assert.Null(await KycPrivateSpool.VerifyAsync(changed, 3, new string('A', 64), 10, default));
        using var oversized = new MemoryStream([1, 2, 3, 4]);
        Assert.Null(await KycPrivateSpool.VerifyAsync(oversized, 3, new string('A', 64), 10, default));
    }
}
