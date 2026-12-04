using System;
using System.Text.Json.Serialization;

namespace Erapkey.Core.Models
{
    /// <summary>
    /// A passkey (WebAuthn discoverable credential) of a login entry, see docs/passkeys.md. Immutable: a change
    /// makes a copy with <c>with</c>. A removed passkey stays as a tombstone (<see cref="Deleted"/>, no
    /// <see cref="PrivateKey"/>), so that sync does not bring it back from a device that still has it.
    /// </summary>
    public sealed record PasskeyData
    {
        /// <summary>COSE algorithm ES256: ECDSA on P-256 with SHA-256.</summary>
        public const int Es256 = -7;

        /// <summary>The ID the site knows the passkey by.</summary>
        public byte[] CredentialId { get; init; }

        /// <summary>The site: a domain such as <c>github.com</c>.</summary>
        public string RpId { get; init; }

        public string RpName { get; init; }

        /// <summary>The site's ID of the account, returned on sign-in.</summary>
        public byte[] UserHandle { get; init; }

        public string UserName { get; init; }

        public string UserDisplayName { get; init; }

        /// <summary>COSE algorithm of the key.</summary>
        public int Algorithm { get; init; } = Es256;

        /// <summary>The private key in PKCS#8; null for a tombstone. Never leaves the application.</summary>
        public byte[] PrivateKey { get; init; }

        public DateTimeOffset CreationTime { get; init; }

        public bool Deleted { get; init; }

        /// <summary>Last change of this passkey; on sync the later version of a passkey wins.</summary>
        public DateTimeOffset ModifiedAt { get; init; }

        [JsonIgnore]
        public bool IsLive => !Deleted && PrivateKey != null;

        internal bool HasId(ReadOnlySpan<byte> credentialId) => CredentialId.AsSpan().SequenceEqual(credentialId);

        internal bool IsSameAccount(PasskeyData other) =>
            string.Equals(RpId, other.RpId, StringComparison.OrdinalIgnoreCase) &&
            UserHandle.AsSpan().SequenceEqual(other.UserHandle);

        internal PasskeyData ToTombstone(DateTimeOffset now) => this with { Deleted = true, PrivateKey = null, ModifiedAt = now };
    }
}
