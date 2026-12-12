using Erapkey.Core.Models;
using Erapkey.Core.Services;
using System.Collections.Generic;

namespace Erapkey.Core.Sessions
{
    /// <summary>
    /// What the entries list shows and searches for one entry, the same on every platform: the name and notes, plus
    /// the texts of its type (the Windows list uses the same fields). Never includes secrets.
    /// </summary>
    public static class EntryTexts
    {
        public static string Title(Credential credential) => credential.NameField?.Value ?? "";

        /// <summary>The second line of a list row: the login or site, the masked card number, the host, the key type.</summary>
        public static string Subtitle(Credential credential) => credential.Type switch
        {
            CredentialType.Card => CardNumbers.Mask(credential.Card?.Number) ?? "",
            CredentialType.Host => FirstNonEmpty(credential.Host?.Username is { Length: > 0 } user && credential.Host.Hostname is { Length: > 0 } host
                ? $"{user}@{host}" : null, credential.Host?.Hostname),
            CredentialType.SshKey => SshKeys.TryParsePublicKey(credential.SshKey?.PublicKey, out var keyType, out _, out var comment)
                ? FirstNonEmpty(comment, keyType) : "",
            _ => FirstNonEmpty(credential.Login?.LoginField?.Value, credential.Login?.SiteField?.Value),
        };

        public static IEnumerable<string> SearchTexts(Credential credential)
        {
            yield return credential.NameField?.Value;
            yield return credential.OtherField?.Value;
            switch (credential.Type)
            {
                case CredentialType.Card:
                    yield return credential.Card?.Holder;
                    yield return CardNumbers.Mask(credential.Card?.Number);
                    var brand = credential.Card?.Brand ?? CardNumbers.GetBrand(credential.Card?.Number);
                    if (brand is not CardBrand.Unknown and not CardBrand.Other)
                        yield return brand.ToString();
                    break;
                case CredentialType.Host:
                    yield return credential.Host?.Hostname;
                    yield return credential.Host?.Username;
                    break;
                case CredentialType.SshKey:
                    yield return credential.SshKey?.PublicKey;
                    break;
                default:
                    yield return credential.Login?.LoginField?.Value;
                    yield return credential.Login?.SiteField?.Value;
                    break;
            }
        }

        private static string FirstNonEmpty(params string[] values)
        {
            foreach (var value in values)
            {
                if (!string.IsNullOrWhiteSpace(value))
                    return value;
            }
            return "";
        }
    }
}
