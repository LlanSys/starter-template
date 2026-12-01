namespace ST.Infrastructure.Features.IAM.AspNetCoreIdentity.CommandHandlers;

/// <summary>
/// Confirms that an uploaded profile picture's bytes match its declared image type, so a file cannot be
/// stored and served as an image just by claiming an image content type.
/// </summary>
internal static class ProfilePictureSignature
{
    private const int HeaderLength = 12;

    /// <summary>
    /// Returns true when the stream starts with the signature of <paramref name="contentType"/>.
    /// The stream is left positioned at its start.
    /// </summary>
    public static async Task<bool> MatchesAsync(Stream content, string contentType, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);

        var header = new byte[HeaderLength];
        content.Position = 0;
        var read = await content.ReadAtLeastAsync(header, HeaderLength, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        content.Position = 0;

        return contentType.ToLowerInvariant() switch
        {
            "image/jpeg" or "image/jpg" => read >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF,
            "image/png" => read >= 8 && header.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
            "image/webp" => read >= 12 && header.AsSpan(0, 4).SequenceEqual("RIFF"u8) && header.AsSpan(8, 4).SequenceEqual("WEBP"u8),
            _ => false
        };
    }
}
