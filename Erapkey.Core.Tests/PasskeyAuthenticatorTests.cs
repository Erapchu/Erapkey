using Erapkey.Core.Models;
using Erapkey.Core.Services.Passkeys;
using Fido2NetLib;
using Fido2NetLib.Objects;
using System;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace Erapkey.Core.Tests
{
    /// <summary>Passkeys made by <see cref="PasskeyAuthenticator"/>, checked by a WebAuthn relying party library as a site would.</summary>
    public class PasskeyAuthenticatorTests
    {
        private const string RpId = "example.com";
        private const string Origin = "https://example.com";
        private static readonly DateTimeOffset Now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
        private static readonly PasskeyUser Alice = new([1, 2, 3, 4, 5, 6, 7, 8], "alice", "Alice");

        private static Fido2 RelyingParty() => new(new Fido2Configuration
        {
            RPID = RpId,
            RPName = "Example",
            Origins = new HashSet<string> { Origin },
        }, null);

        private static byte[] ClientData(string type, byte[] challenge) => Encoding.UTF8.GetBytes(
            $$"""{"type":"{{type}}","challenge":"{{Base64Url.EncodeToString(challenge)}}","origin":"{{Origin}}","crossOrigin":false}""");

        [Fact]
        public async Task CreatedPasskey_IsRegisteredAndSignsInAtTheSite()
        {
            var site = RelyingParty();
            var createOptions = site.RequestNewCredential(new RequestNewCredentialParams
            {
                User = new Fido2User { Id = Alice.Handle, Name = Alice.Name, DisplayName = Alice.DisplayName },
                AuthenticatorSelection = new AuthenticatorSelection
                {
                    ResidentKey = ResidentKeyRequirement.Required,
                    UserVerification = UserVerificationRequirement.Required,
                },
                AttestationPreference = AttestationConveyancePreference.None,
            });

            var creation = PasskeyAuthenticator.Create(RpId, "Example", Alice, userVerified: true, Now);
            var credentialId = creation.Passkey.CredentialId;
            var registered = await site.MakeNewCredentialAsync(new MakeNewCredentialParams
            {
                AttestationResponse = new AuthenticatorAttestationRawResponse
                {
                    Id = Base64Url.EncodeToString(credentialId),
                    RawId = credentialId,
                    Type = PublicKeyCredentialType.PublicKey,
                    Response = new AuthenticatorAttestationRawResponse.AttestationResponse
                    {
                        AttestationObject = creation.AttestationObject,
                        ClientDataJson = ClientData("webauthn.create", createOptions.Challenge),
                        Transports = [AuthenticatorTransport.Internal],
                    },
                    ClientExtensionResults = new AuthenticationExtensionsClientOutputs(),
                },
                OriginalOptions = createOptions,
                IsCredentialIdUniqueToUserCallback = (_, _) => Task.FromResult(true),
            }, TestContext.Current.CancellationToken);

            Assert.Equal(credentialId, registered.Id);
            Assert.Equal(new Guid("efedfcf5-c023-41c4-9395-ce89de3f7141"), registered.AaGuid);
            Assert.Equal(0u, registered.SignCount);
            Assert.True(registered.IsBackupEligible);
            Assert.True(registered.IsBackedUp);

            var assertionOptions = site.GetAssertionOptions(new GetAssertionOptionsParams
            {
                AllowedCredentials = [new PublicKeyCredentialDescriptor(credentialId)],
                UserVerification = UserVerificationRequirement.Required,
            });
            var clientData = ClientData("webauthn.get", assertionOptions.Challenge);
            var assertion = PasskeyAuthenticator.Sign(creation.Passkey, SHA256.HashData(clientData), userVerified: true);

            var verified = await site.MakeAssertionAsync(new MakeAssertionParams
            {
                AssertionResponse = new AuthenticatorAssertionRawResponse
                {
                    Id = Base64Url.EncodeToString(assertion.CredentialId),
                    RawId = assertion.CredentialId,
                    Type = PublicKeyCredentialType.PublicKey,
                    Response = new AuthenticatorAssertionRawResponse.AssertionResponse
                    {
                        AuthenticatorData = assertion.AuthenticatorData,
                        Signature = assertion.Signature,
                        ClientDataJson = clientData,
                        UserHandle = assertion.UserHandle,
                    },
                    ClientExtensionResults = new AuthenticationExtensionsClientOutputs(),
                },
                OriginalOptions = assertionOptions,
                StoredPublicKey = registered.PublicKey,
                StoredSignatureCounter = registered.SignCount,
                IsUserHandleOwnerOfCredentialIdCallback = (args, _) => Task.FromResult(args.UserHandle.SequenceEqual(Alice.Handle)),
            }, TestContext.Current.CancellationToken);

            Assert.Equal(credentialId, verified.CredentialId);
        }

        [Fact]
        public void Create_BuildsAuthenticatorDataAndCoseKey()
        {
            var creation = PasskeyAuthenticator.Create(RpId, "Example", Alice, userVerified: false, Now);
            var data = creation.AuthenticatorData;

            Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(RpId)), data[..32]);
            Assert.Equal(0x01 | 0x08 | 0x10 | 0x40, data[32]); // UP, BE, BS, AT; no UV
            Assert.Equal(0u, BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(33)));
            Assert.Equal(PasskeyAuthenticator.Aaguid.ToArray(), data[37..53]);
            Assert.Equal(16, BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(53)));
            Assert.Equal(creation.Passkey.CredentialId, data[55..71]);

            var reader = new CborReader(data[71..], CborConformanceMode.Ctap2Canonical);
            Assert.Equal(5, reader.ReadStartMap());
            Assert.Equal((1, 2), (reader.ReadInt32(), reader.ReadInt32()));
            Assert.Equal((3, -7), (reader.ReadInt32(), reader.ReadInt32()));
            Assert.Equal((-1, 1), (reader.ReadInt32(), reader.ReadInt32()));
            Assert.Equal(-2, reader.ReadInt32());
            var x = reader.ReadByteString();
            Assert.Equal(-3, reader.ReadInt32());
            var y = reader.ReadByteString();
            reader.ReadEndMap();
            Assert.Equal(0, reader.BytesRemaining);

            using var publicKey = ECDsa.Create();
            publicKey.ImportSubjectPublicKeyInfo(creation.PublicKey, out _);
            var point = publicKey.ExportParameters(false).Q;
            Assert.Equal(point.X, x);
            Assert.Equal(point.Y, y);

            Assert.Equal(RpId, creation.Passkey.RpId);
            Assert.Equal(Alice.Handle, creation.Passkey.UserHandle);
            Assert.Equal(Now, creation.Passkey.CreationTime);
            Assert.True(creation.Passkey.IsLive);
        }

        [Fact]
        public void Sign_SetsUserVerifiedOnlyWhenAsked_AndSignatureVerifies()
        {
            var creation = PasskeyAuthenticator.Create(RpId, null, Alice, userVerified: true, Now);
            var hash = SHA256.HashData("client data"u8);
            using var publicKey = ECDsa.Create();
            publicKey.ImportSubjectPublicKeyInfo(creation.PublicKey, out _);

            foreach (var verified in new[] { false, true })
            {
                var assertion = PasskeyAuthenticator.Sign(creation.Passkey, hash, verified);
                Assert.Equal(37, assertion.AuthenticatorData.Length);
                Assert.Equal(verified ? 0x1D : 0x19, assertion.AuthenticatorData[32]);
                Assert.True(publicKey.VerifyData((byte[])[.. assertion.AuthenticatorData, .. hash], assertion.Signature,
                    HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
            }
        }

        [Fact]
        public void InvalidInput_IsRejected()
        {
            var creation = PasskeyAuthenticator.Create(RpId, null, Alice, userVerified: false, Now);

            Assert.Throws<ArgumentException>(() => PasskeyAuthenticator.Sign(creation.Passkey.ToTombstone(Now), new byte[32], false));
            Assert.Throws<ArgumentException>(() => PasskeyAuthenticator.Sign(creation.Passkey, new byte[20], false));
            Assert.Throws<ArgumentException>(() => PasskeyAuthenticator.Create(RpId, null, Alice with { Handle = new byte[65] }, false, Now));
            Assert.Throws<ArgumentException>(() => PasskeyAuthenticator.Create(RpId, null, Alice with { Handle = [] }, false, Now));
        }

        [Fact]
        public void GetInfo_DescribesErapkey()
        {
            var reader = new CborReader(PasskeyAuthenticator.EncodeGetInfo(), CborConformanceMode.Ctap2Canonical);

            Assert.Equal(5, reader.ReadStartMap());
            Assert.Equal(1, reader.ReadInt32());
            Assert.Equal(2, reader.ReadStartArray());
            Assert.Equal("FIDO_2_0", reader.ReadTextString());
            Assert.Equal("FIDO_2_1", reader.ReadTextString());
            reader.ReadEndArray();
            Assert.Equal(3, reader.ReadInt32());
            Assert.Equal(PasskeyAuthenticator.Aaguid.ToArray(), reader.ReadByteString());
            Assert.Equal(4, reader.ReadInt32());
            Assert.Equal(3, reader.ReadStartMap());
            foreach (var option in new[] { "rk", "up", "uv" })
            {
                Assert.Equal(option, reader.ReadTextString());
                Assert.True(reader.ReadBoolean());
            }
            reader.ReadEndMap();
            Assert.Equal(9, reader.ReadInt32());
            reader.SkipValue();
            Assert.Equal(10, reader.ReadInt32());
            Assert.Equal(1, reader.ReadStartArray());
            Assert.Equal(2, reader.ReadStartMap());
            Assert.Equal("alg", reader.ReadTextString());
            Assert.Equal(-7, reader.ReadInt32());
            Assert.Equal("type", reader.ReadTextString());
            Assert.Equal("public-key", reader.ReadTextString());
            reader.ReadEndMap();
            reader.ReadEndArray();
            reader.ReadEndMap();
            Assert.Equal(0, reader.BytesRemaining);
        }

        [Fact]
        public void Lookup_FindsLivePasskeysOfTheSite()
        {
            var first = PasskeyAuthenticator.Create(RpId, null, Alice, false, Now).Passkey;
            var second = PasskeyAuthenticator.Create(RpId, null, Alice with { Handle = [9] }, false, Now.AddDays(1)).Passkey;
            var removed = PasskeyAuthenticator.Create(RpId, null, Alice with { Handle = [7] }, false, Now).Passkey.ToTombstone(Now);
            var other = PasskeyAuthenticator.Create("other.com", null, Alice, false, Now).Passkey;
            var login = Credential.CreateNew();
            login.Login.Passkeys = [first, removed, other];
            var secondLogin = Credential.CreateNew();
            secondLogin.Login.Passkeys = [second];
            var card = Credential.CreateNew(CredentialType.Card);

            var all = PasskeyLookup.Find([login, secondLogin, card], "EXAMPLE.com");
            Assert.Equal([second, first], all.Select(match => match.Passkey));
            Assert.Same(login, all[1].Credential);

            var allowed = PasskeyLookup.Find([login, secondLogin], RpId, [first.CredentialId, removed.CredentialId]);
            Assert.Same(first, Assert.Single(allowed).Passkey);
        }
    }
}
