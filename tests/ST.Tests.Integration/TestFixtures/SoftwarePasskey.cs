using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace ST.Tests.Integration.TestFixtures;

/// <summary>
/// A passkey held by the test instead of a device: it answers registration and sign-in challenges the way a browser and
/// authenticator do.
/// </summary>
public sealed class SoftwarePasskey : IDisposable
{
    private const byte UserPresent = 0x01;
    private const byte UserVerified = 0x04;
    private const byte HasAttestedCredential = 0x40;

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

    /// <summary>Whether the holder proves who they are with a PIN or biometrics, or only touches the key.</summary>
    public bool VerifiesUser { get; set; } = true;

    private byte UserFlags => VerifiesUser ? (byte)(UserPresent | UserVerified) : UserPresent;

    /// <summary>Answers the given registration options, without attestation.</summary>
    public JsonElement Register(JsonElement options, string origin)
    {
        var rpId = options.GetProperty("rp").GetProperty("id").GetString()!;
        byte[] authenticatorData =
        [
            .. AuthenticatorData(rpId, (byte)(UserFlags | HasAttestedCredential), 0),
            .. new byte[16],
            0,
            (byte)CredentialId.Length,
            .. CredentialId,
            .. PublicKey
        ];

        // {"fmt": "none", "attStmt": {}, "authData": bytes}
        byte[] attestation =
        [
            0xA3,
            0x63, .. "fmt"u8, 0x64, .. "none"u8,
            0x67, .. "attStmt"u8, 0xA0,
            0x68, .. "authData"u8, 0x58, (byte)authenticatorData.Length, .. authenticatorData
        ];

        var id = WebEncoders.Base64UrlEncode(CredentialId);
        return JsonSerializer.SerializeToElement(new
        {
            id,
            rawId = id,
            type = "public-key",
            response = new
            {
                attestationObject = WebEncoders.Base64UrlEncode(attestation),
                clientDataJSON = WebEncoders.Base64UrlEncode(ClientData("webauthn.create", options, origin)),
                transports = Array.Empty<string>()
            }
        });
    }

    /// <summary>Answers the given sign-in options for the account the passkey was registered to.</summary>
    public JsonElement Sign(JsonElement options, string origin, string userId, uint signatureCounter)
    {
        var clientData = ClientData("webauthn.get", options, origin);
        var authenticatorData = AuthenticatorData(
            options.GetProperty("rpId").GetString()!,
            UserFlags,
            signatureCounter);

        var signature = _key.SignData(
            [.. authenticatorData, .. SHA256.HashData(clientData)],
            HashAlgorithmName.SHA256,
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

    public void Dispose() => _key.Dispose();

    private static byte[] ClientData(string type, JsonElement options, string origin)
    {
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            type,
            challenge = options.GetProperty("challenge").GetString(),
            origin,
            crossOrigin = false
        });
    }

    private static byte[] AuthenticatorData(string rpId, byte flags, uint signatureCounter)
    {
        var counter = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32BigEndian(counter, signatureCounter);
        return [.. SHA256.HashData(Encoding.UTF8.GetBytes(rpId)), flags, .. counter];
    }
}
