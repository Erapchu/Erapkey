using Erapkey.Core.Models;
using Erapkey.Core.Services;
using System;

namespace Erapkey.Core.Sessions
{
    /// <summary>
    /// The fields of one entry that a host without the full editor (the iPhone app) changed. Applied onto the stored
    /// <see cref="Credential"/> by <see cref="VaultSession.SaveEntryAsync"/>: a null property keeps the stored value, an
    /// empty string clears it, and everything the patch has no property for (extra fields, the one-time code, future
    /// additions) is kept as stored.
    /// </summary>
    public sealed record EntryPatch
    {
        /// <summary>The entry to change; null creates a new entry of <see cref="Kind"/>.</summary>
        public Guid? Id { get; init; }

        /// <summary>Type of a new entry; when editing it must be the stored type or null.</summary>
        public CredentialType? Kind { get; init; }

        public string Title { get; init; }
        public string Notes { get; init; }

        /// <summary>Group to put the entry in; <see cref="Guid.Empty"/> takes it out of its group, null keeps it.</summary>
        public Guid? GroupId { get; init; }

        public LoginPatch Login { get; init; }
        public CardPatch Card { get; init; }
        public HostPatch Host { get; init; }
        public SshKeyPatch SshKey { get; init; }
    }

    /// <param name="Totp">An <c>otpauth://totp/</c> link or a Base32 secret, as <see cref="TotpService.TryParse"/> reads it;
    /// an empty string removes the one-time code.</param>
    public sealed record LoginPatch(string Username = null, string Website = null, string Password = null, string Totp = null);

    /// <param name="Brand">The network chosen by the user; <see cref="CardBrand.Unknown"/> detects it from the number.</param>
    public sealed record CardPatch(
        string Holder = null, string Number = null, string Expiry = null, string Cvv = null, string Pin = null, CardBrand? Brand = null);

    /// <param name="SshKeyId">The key entry to sign in with; <see cref="Guid.Empty"/> unlinks it.</param>
    public sealed record HostPatch(string Hostname = null, int? Port = null, string Username = null, Guid? SshKeyId = null);

    /// <param name="PublicKey">When null and the private key changes, it is read from the private key.</param>
    public sealed record SshKeyPatch(string PrivateKey = null, string PublicKey = null, string Passphrase = null);

    /// <summary>A patch that cannot be saved: the message says why, in words for the user.</summary>
    public sealed class EntryPatchException(string message) : ArgumentException(message);

    internal static class EntryPatches
    {
        /// <summary>Applies <paramref name="patch"/> onto <paramref name="credential"/>, a copy the caller owns.</summary>
        public static void Apply(Credential credential, EntryPatch patch)
        {
            if (patch.Title is { } title)
                credential.NameField.Value = title.Trim();
            if (patch.Notes is { } notes)
                credential.OtherField.Value = notes;

            switch (credential.Type)
            {
                case CredentialType.Login when patch.Login is { } login:
                    if (login.Username is { } username)
                        credential.Login.LoginField.Value = username;
                    if (login.Website is { } website)
                        credential.Login.SiteField.Value = website.Trim();
                    if (login.Password is { } password)
                        credential.Login.PasswordField.Value = password;
                    if (login.Totp is { } totp)
                    {
                        if (string.IsNullOrWhiteSpace(totp))
                            credential.Login.Totp = null;
                        else if (TotpService.TryParse(totp, out var configuration))
                            credential.Login.Totp = configuration;
                        else
                            throw new EntryPatchException("The one-time code key is not valid.");
                    }
                    break;
                case CredentialType.Card when patch.Card is { } card:
                    if (card.Holder is { } holder)
                        credential.Card.Holder = holder.Trim();
                    if (card.Number is { } number)
                        credential.Card.Number = string.IsNullOrWhiteSpace(number) ? null : CardNumbers.Format(number.Trim());
                    if (card.Expiry is { } expiry)
                        credential.Card.Expiry = string.IsNullOrWhiteSpace(expiry) ? null : expiry.Trim();
                    if (card.Cvv is { } cvv)
                        credential.Card.Cvv = cvv;
                    if (card.Pin is { } pin)
                        credential.Card.Pin = pin;
                    if (card.Brand is { } brand)
                        credential.Card.Brand = brand == CardBrand.Unknown ? null : brand;
                    break;
                case CredentialType.Host when patch.Host is { } host:
                    if (host.Hostname is { } hostname)
                        credential.Host.Hostname = hostname.Trim();
                    if (host.Port is { } port)
                    {
                        if (port is < 1 or > 65535)
                            throw new EntryPatchException("The port must be a number from 1 to 65535.");
                        credential.Host.Port = port == HostData.DefaultPort ? null : port;
                    }
                    if (host.Username is { } user)
                        credential.Host.Username = user.Trim();
                    if (host.SshKeyId is { } keyId)
                        credential.Host.SshKeyId = keyId == Guid.Empty ? null : keyId;
                    break;
                case CredentialType.SshKey when patch.SshKey is { } key:
                    if (key.PrivateKey is { } privateKey)
                    {
                        credential.SshKey.PrivateKey = string.IsNullOrWhiteSpace(privateKey) ? null : privateKey;
                        if (key.PublicKey is null)
                            credential.SshKey.PublicKey = SshKeys.TryGetPublicKey(privateKey, out var derived) ? derived : null;
                    }
                    if (key.PublicKey is { } publicKey)
                        credential.SshKey.PublicKey = string.IsNullOrWhiteSpace(publicKey) ? null : publicKey.Trim();
                    if (key.Passphrase is { } passphrase)
                        credential.SshKey.Passphrase = passphrase;
                    break;
            }

            if (string.IsNullOrWhiteSpace(credential.NameField.Value))
                throw new EntryPatchException("The entry needs a name.");
        }
    }
}
