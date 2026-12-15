using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace ST.Tests.Integration.TestFixtures;

/// <summary>
/// A passkey held by the test instead of a device: it signs a sign-in challenge the way a browser and authenticator do.
/// </summary>
public sealed class SoftwarePasskey : IDisposable
{
    private const byte UserPresentAndVerified = 0x05;

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public byte[] CredentialId { get; } = Guid.CreateVersion7().ToByteArray();

    /// <summary>The public key as a COSE ES256 key, which is how the server stores it.</summary>
    public byte[] PublicKey
    {
        get
        {
            var point = _key.ExportParameters(false).Q;

            // {1: 2 (EC2), 3: -7 (ES256), -1: 1 (P-256), -2: x, -3: y}
            return [0xA5, 0x01, 0x02, 0x03, 0x26, 0x20, 0x01, 0x21, 0x58, 0x20, .. point.X!, 0x22, 0x58, 0x20, .. point.Y!];
        }
    }

    /// <summary>Answers the given sign-in options for the account the passkey was registered to.</summary>
    public JsonElement Sign(JsonElement options, string origin, string userId, uint signatureCounter)
    {
        var clientData = JsonSerializer.SerializeToUtf8Bytes(new
        {
            type = "webauthn.get",
            challenge = options.GetProperty("challenge").GetString(),
            origin,
            crossOrigin = false
        });

        var counter = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32BigEndian(counter, signatureCounter);
        byte[] authenticatorData =
        [
            .. SHA256.HashData(Encoding.UTF8.GetBytes(options.GetProperty("rpId").GetString()!)),
            UserPresentAndVerified,
            .. counter
        ];

        var signature = _key.SignData([.. authenticatorData, .. SHA256.HashData(clientData)], HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence);

        var id = WebEncoders.Base64UrlEncode(CredentialId);
        return JsonSerializer.SerializeToElement(new
        {
            id,
            rawId = id,
            type = "public-key",
            response = new
            {
                authenticatorData = WebEncoders.Base64UrlEncode(authenticatorData),
                clientDataJSON = WebEncoders.Base64UrlEncode(clientData),
                signature = WebEncoders.Base64UrlEncode(signature),
                userHandle = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(userId))
            }
        });
    }

    public void Dispose()
    {
        _key.Dispose();
    }
}
