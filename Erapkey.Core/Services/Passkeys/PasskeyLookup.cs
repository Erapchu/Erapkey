using Erapkey.Core.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Erapkey.Core.Services.Passkeys
{
    /// <summary>A live passkey and the login that holds it.</summary>
    public sealed record PasskeyMatch(Credential Credential, PasskeyData Passkey);

    /// <summary>Finds the passkeys a site may use.</summary>
    public static class PasskeyLookup
    {
        /// <summary>
        /// Live passkeys of <paramref name="rpId"/> in <paramref name="credentials"/> (pass the entries that are not in
        /// the trash). With a non-empty <paramref name="credentialIds"/>, only those passkeys: the allow list of a
        /// sign-in or the exclude list of a creation. The rpId is compared exactly, ignoring case; the caller has
        /// already checked that the requesting origin may use it.
        /// </summary>
        public static IReadOnlyList<PasskeyMatch> Find(IEnumerable<Credential> credentials, string rpId,
            IReadOnlyCollection<byte[]> credentialIds = null)
        {
            ArgumentNullException.ThrowIfNull(credentials);
            ArgumentException.ThrowIfNullOrEmpty(rpId);
            return credentials
                .Where(credential => credential.Type == CredentialType.Login && credential.Login?.Passkeys != null)
                .SelectMany(credential => credential.Login.Passkeys
                    .Where(passkey => passkey.IsLive &&
                        string.Equals(passkey.RpId, rpId, StringComparison.OrdinalIgnoreCase) &&
                        (credentialIds is not { Count: > 0 } || credentialIds.Any(id => passkey.HasId(id))))
                    .Select(passkey => new PasskeyMatch(credential, passkey)))
                .OrderByDescending(match => match.Passkey.CreationTime)
                .ToList();
        }
    }
}
