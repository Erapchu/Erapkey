using Erapkey.Core.Models;
using System;
using System.Buffers.Binary;
using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Text;

namespace Erapkey.Core.Services.Passkeys
{
    /// <summary>The account a site creates a passkey for.</summary>
    /// <param name="Handle">The site's ID of the account, 1 to 64 bytes.</param>
    public sealed record PasskeyUser(byte[] Handle, string Name, string DisplayName);

    /// <summary>A new passkey and what goes back to the site.</summary>
    /// <param name="Passkey">To be saved in the vault; holds the private key.</param>
    /// <param name="AuthenticatorData">With the attested credential data (AAGUID, credential ID, public key).</param>
    /// <param name="AttestationObject">CBOR, format <c>none</c>.</param>
    /// <param name="PublicKey">The public key as SubjectPublicKeyInfo, for clients that report it separately.</param>
    public sealed record PasskeyCreation(PasskeyData Passkey, byte[] AuthenticatorData, byte[] AttestationObject, byte[] PublicKey);

    /// <summary>A sign-in with a passkey: what goes back to the site.</summary>
    public sealed record PasskeyAssertion(byte[] CredentialId, byte[] AuthenticatorData, byte[] Signature, byte[] UserHandle);

    /// <summary>
    /// The two operations of a CTAP2 authenticator (<c>authenticatorMakeCredential</c>, <c>authenticatorGetAssertion</c>)
    /// over passkeys of the vault, independent of the channel that asks (the Windows plugin provider, the browser
    /// extension). The caller checks the site and gets the user's consent and verification first; this class builds
    /// keys, authenticator data and signatures. See docs/passkeys.md.
    /// </summary>
    public static class PasskeyAuthenticator
    {
        /// <summary>AAGUID of Erapkey in byte order (efedfcf5-c023-41c4-9395-ce89de3f7141); sites show the provider by it.</summary>
        public static ReadOnlySpan<byte> Aaguid =>
            [0xef, 0xed, 0xfc, 0xf5, 0xc0, 0x23, 0x41, 0xc4, 0x93, 0x95, 0xce, 0x89, 0xde, 0x3f, 0x71, 0x41];

        internal const int CredentialIdLength = 16;
        internal const int MaxUserHandleLength = 64;

        // Flags of authenticator data (WebAuthn §6.1).
        internal const byte UserPresent = 0x01;
        internal const byte UserVerified = 0x04;
        internal const byte BackupEligible = 0x08;
        internal const byte BackedUp = 0x10;
        internal const byte AttestedCredentialData = 0x40;

        /// <summary>Whether a key of this COSE algorithm can be created. ES256 for now.</summary>
        public static bool IsSupported(int algorithm) => algorithm == PasskeyData.Es256;

        /// <summary>
        /// Creates a passkey for <paramref name="rpId"/>: a new P-256 key and a random credential ID. The attestation
        /// is <c>none</c>, so the client data hash is not part of it. <paramref name="userVerified"/> sets the UV flag:
        /// pass true only when the user was actually verified for this request.
        /// </summary>
        public static PasskeyCreation Create(string rpId, string rpName, PasskeyUser user, bool userVerified, DateTimeOffset now)
        {
            ArgumentException.ThrowIfNullOrEmpty(rpId);
            ArgumentNullException.ThrowIfNull(user);
            if (user.Handle is not { Length: > 0 and <= MaxUserHandleLength })
                throw new ArgumentException($"The user handle must be 1 to {MaxUserHandleLength} bytes.", nameof(user));

            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var credentialId = RandomNumberGenerator.GetBytes(CredentialIdLength);
            var coseKey = EncodeCoseKey(key.ExportParameters(includePrivateParameters: false));

            var attested = new byte[Aaguid.Length + 2 + credentialId.Length + coseKey.Length];
            Aaguid.CopyTo(attested);
            BinaryPrimitives.WriteUInt16BigEndian(attested.AsSpan(Aaguid.Length), (ushort)credentialId.Length);
            credentialId.CopyTo(attested, Aaguid.Length + 2);
            coseKey.CopyTo(attested, Aaguid.Length + 2 + credentialId.Length);

            var authenticatorData = BuildAuthenticatorData(rpId, Flags(userVerified) | AttestedCredentialData, attested);
            var passkey = new PasskeyData
            {
                CredentialId = credentialId,
                RpId = rpId,
                RpName = rpName,
                UserHandle = (byte[])user.Handle.Clone(),
                UserName = user.Name,
                UserDisplayName = user.DisplayName,
                Algorithm = PasskeyData.Es256,
                PrivateKey = key.ExportPkcs8PrivateKey(),
                CreationTime = now,
                ModifiedAt = now,
            };
            return new PasskeyCreation(passkey, authenticatorData, EncodeNoneAttestation(authenticatorData), key.ExportSubjectPublicKeyInfo());
        }

        /// <summary>
        /// Signs a sign-in to the passkey's site: authenticator data without attested data, and an ECDSA signature
        /// over it and <paramref name="clientDataHash"/> (SHA-256 of the client data JSON).
        /// </summary>
        public static PasskeyAssertion Sign(PasskeyData passkey, ReadOnlySpan<byte> clientDataHash, bool userVerified)
        {
            ArgumentNullException.ThrowIfNull(passkey);
            if (!passkey.IsLive)
                throw new ArgumentException("The passkey has been removed.", nameof(passkey));
            if (!IsSupported(passkey.Algorithm))
                throw new NotSupportedException($"COSE algorithm {passkey.Algorithm} is not supported.");
            if (clientDataHash.Length != SHA256.HashSizeInBytes)
                throw new ArgumentException("The client data hash must be a SHA-256 hash.", nameof(clientDataHash));

            var authenticatorData = BuildAuthenticatorData(passkey.RpId, Flags(userVerified), []);
            var signed = new byte[authenticatorData.Length + clientDataHash.Length];
            authenticatorData.CopyTo(signed, 0);
            clientDataHash.CopyTo(signed.AsSpan(authenticatorData.Length));

            using var key = ECDsa.Create();
            key.ImportPkcs8PrivateKey(passkey.PrivateKey, out _);
            var signature = key.SignData(signed, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
            return new PasskeyAssertion(passkey.CredentialId, authenticatorData, signature, passkey.UserHandle);
        }

        /// <summary>
        /// The CTAP2 <c>authenticatorGetInfo</c> response describing Erapkey: CTAP 2.0 and 2.1, the AAGUID, resident keys,
        /// user presence and built-in user verification, ES256. The Windows provider registers it.
        /// </summary>
        public static byte[] EncodeGetInfo()
        {
            var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
            writer.WriteStartMap(5);
            writer.WriteInt32(0x01); // versions
            writer.WriteStartArray(2);
            writer.WriteTextString("FIDO_2_0");
            writer.WriteTextString("FIDO_2_1");
            writer.WriteEndArray();
            writer.WriteInt32(0x03); // aaguid
            writer.WriteByteString(Aaguid);
            writer.WriteInt32(0x04); // options
            writer.WriteStartMap(3);
            writer.WriteTextString("rk");
            writer.WriteBoolean(true);
            writer.WriteTextString("up");
            writer.WriteBoolean(true);
            writer.WriteTextString("uv");
            writer.WriteBoolean(true);
            writer.WriteEndMap();
            writer.WriteInt32(0x09); // transports
            writer.WriteStartArray(1);
            writer.WriteTextString("internal");
            writer.WriteEndArray();
            writer.WriteInt32(0x0A); // algorithms
            writer.WriteStartArray(1);
            writer.WriteStartMap(2);
            writer.WriteTextString("alg");
            writer.WriteInt32(PasskeyData.Es256);
            writer.WriteTextString("type");
            writer.WriteTextString("public-key");
            writer.WriteEndMap();
            writer.WriteEndArray();
            writer.WriteEndMap();
            return writer.Encode();
        }

        // Every passkey is synced with the vault, so it is backup eligible and backed up.
        private static byte Flags(bool userVerified) =>
            (byte)(UserPresent | BackupEligible | BackedUp | (userVerified ? UserVerified : 0));

        /// <summary>SHA-256 of the rpId, flags, a zero signature counter, then the attested credential data if any.</summary>
        internal static byte[] BuildAuthenticatorData(string rpId, int flags, ReadOnlySpan<byte> attestedCredentialData)
        {
            var data = new byte[SHA256.HashSizeInBytes + 1 + 4 + attestedCredentialData.Length];
            SHA256.HashData(Encoding.UTF8.GetBytes(rpId), data);
            data[SHA256.HashSizeInBytes] = (byte)flags;
            // The counter stays 0: synced passkeys cannot keep one consistent across devices.
            attestedCredentialData.CopyTo(data.AsSpan(SHA256.HashSizeInBytes + 1 + 4));
            return data;
        }

        /// <summary>An EC2 P-256 public key as a COSE_Key for ES256, in CTAP2 canonical CBOR.</summary>
        internal static byte[] EncodeCoseKey(ECParameters parameters)
        {
            var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
            writer.WriteStartMap(5);
            writer.WriteInt32(1);  // kty
            writer.WriteInt32(2);  // EC2
            writer.WriteInt32(3);  // alg
            writer.WriteInt32(PasskeyData.Es256);
            writer.WriteInt32(-1); // crv
            writer.WriteInt32(1);  // P-256
            writer.WriteInt32(-2); // x
            writer.WriteByteString(parameters.Q.X);
            writer.WriteInt32(-3); // y
            writer.WriteByteString(parameters.Q.Y);
            writer.WriteEndMap();
            return writer.Encode();
        }

        private static byte[] EncodeNoneAttestation(byte[] authenticatorData)
        {
            var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
            writer.WriteStartMap(3);
            writer.WriteTextString("fmt");
            writer.WriteTextString("none");
            writer.WriteTextString("attStmt");
            writer.WriteStartMap(0);
            writer.WriteEndMap();
            writer.WriteTextString("authData");
            writer.WriteByteString(authenticatorData);
            writer.WriteEndMap();
            return writer.Encode();
        }
    }
}
