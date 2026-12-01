using ST.Infrastructure.Features.IAM.AspNetCoreIdentity.CommandHandlers;

namespace ST.Tests.Unit.Features.IAM;

public class ProfilePictureSignatureTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1];
    private static readonly byte[] WebP = [(byte)'R', (byte)'I', (byte)'F', (byte)'F', 0x24, 0, 0, 0, (byte)'W', (byte)'E', (byte)'B', (byte)'P'];
    private static readonly byte[] Text = "this is not an image"u8.ToArray();

    public static TheoryData<byte[], string, bool> Cases => new()
    {
        { Png, "image/png", true },
        { Jpeg, "image/jpeg", true },
        { Jpeg, "IMAGE/JPG", true },
        { WebP, "image/webp", true },
        { Text, "image/png", false },
        { Text, "image/jpeg", false },
        { Png, "image/jpeg", false },
        { Jpeg, "image/webp", false },
        { Png, "image/gif", false },
        { [0x89, 0x50], "image/png", false },
        { [], "image/png", false }
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Bytes_must_match_the_declared_image_type(byte[] bytes, string contentType, bool expected)
    {
        using var stream = new MemoryStream(bytes);

        Assert.Equal(expected, await ProfilePictureSignature.MatchesAsync(stream, contentType, CancellationToken.None));
    }

    [Fact]
    public async Task Stream_is_rewound_for_storage()
    {
        using var stream = new MemoryStream(Png);
        stream.Position = 5;

        await ProfilePictureSignature.MatchesAsync(stream, "image/png", CancellationToken.None);

        Assert.Equal(0, stream.Position);
    }
}
