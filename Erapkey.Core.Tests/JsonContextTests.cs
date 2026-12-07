using Erapkey.Core.Authorization.Responses;
using Erapkey.Core.Models;
using Erapkey.Core.Serialization;
using Erapkey.Core.Services.Browser;
using System;
using System.Collections.Generic;
using System.Text.Json;
using Xunit;

namespace Erapkey.Core.Tests
{
    /// <summary>
    /// The source-generated metadata must write exactly what the reflection serializer wrote before it,
    /// or files of earlier versions and of other devices would read differently.
    /// </summary>
    public class JsonContextTests
    {
        [Fact]
        public void Vault_IsWrittenAsByTheReflectionSerializer()
        {
            var vault = FullVault();

            var generated = JsonSerializer.Serialize(vault, CoreJsonContext.Default.PasswordVault);

            Assert.Equal(JsonSerializer.Serialize(vault), generated);
            // Reading must match too (the model itself turns unset times into UTC ones, so compare the two readers).
            Assert.Equal(
                JsonSerializer.Serialize(JsonSerializer.Deserialize<PasswordVault>(generated)),
                JsonSerializer.Serialize(JsonSerializer.Deserialize(generated, CoreJsonContext.Default.PasswordVault)));
        }

        [Fact]
        public void ProtectedFiles_AreWrittenAsByTheReflectionSerializer()
        {
            var oauth = new OAuthInfo { AccessToken = "access", RefreshToken = "refresh", ExpiresIn = 3600, CreationTime = DateTimeOffset.UnixEpoch };
            var pairings = new List<BrowserPairing>
            {
                new(Guid.NewGuid(), "Chrome", "chrome", "public", "private", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch),
            };

            Assert.Equal(JsonSerializer.Serialize(oauth), JsonSerializer.Serialize(oauth, CoreJsonContext.Default.OAuthInfo));
            Assert.Equal(JsonSerializer.Serialize(pairings), JsonSerializer.Serialize(pairings, CoreJsonContext.Default.ListBrowserPairing));
        }

        [Fact]
        public void TokenResponse_ReadsExpiresInAsNumberOrString()
        {
            var number = JsonSerializer.Deserialize("""{"access_token":"a","expires_in":3600}""", CoreJsonContext.Default.TokenResponse);
            var text = JsonSerializer.Deserialize("""{"access_token":"a","expires_in":"3600"}""", CoreJsonContext.Default.TokenResponse);

            Assert.Equal(3600, number.ExpiresIn);
            Assert.Equal(3600, text.ExpiresIn);
        }

        private static PasswordVault FullVault()
        {
            var time = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            var offset = new DateTimeOffset(time);
            var groupId = Guid.NewGuid();

            var login = Credential.CreateNew(CredentialType.Login);
            login.NameField.Value = "GitHub";
            login.Login.LoginField.Value = "alex@example.com";
            login.Login.PasswordField.Value = "пароль \"quoted\" <tag>";
            login.Login.SiteField.Value = "https://github.com";
            login.Login.Totp = new TotpConfiguration { SecretBase32 = "JBSWY3DPEHPK3PXP", Algorithm = TotpAlgorithm.Sha256 };
            login.Login.PasswordHistory = [new PasswordHistoryEntry { Password = "old", ChangedAtUtc = offset }];
            login.AdditionalFields.Add(new PassField { Name = "Recovery", Value = "code" });
            login.LastModifiedTime = time;
            login.CreationTime = time;

            var ssh = Credential.CreateNew(CredentialType.SshKey);
            ssh.SshKey.PrivateKey = "-----BEGIN OPENSSH PRIVATE KEY-----";
            ssh.SshKey.PublicKey = "ssh-ed25519 AAAA";

            var card = Credential.CreateNew(CredentialType.Card);
            card.Card.Number = "4111111111111111";
            card.Card.Brand = CardBrand.Visa;

            var host = Credential.CreateNew(CredentialType.Host);
            host.Host.Hostname = "example.com";
            host.Host.Port = 22;
            host.Host.SshKeyId = ssh.Id;

            return new PasswordVault
            {
                Credentials = [login, ssh, card, host],
                Groups = { [groupId] = new GroupChange(new PasswordGroup(groupId, "Work", "folder"), offset) },
                Assignments = { [login.Id] = new GroupAssignment(groupId, offset) },
                DeletedCredentials = { [Guid.NewGuid()] = offset },
                Trash = { [card.Id] = new TrashState(offset, offset) },
                MasterPasswordChangedAt = offset,
            };
        }
    }
}
