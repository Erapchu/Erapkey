using Erapkey.Core.Models;
using Erapkey.Core.Services;

namespace Erapkey.Web.Services;

/// <summary>An entry of the list: the credential with the texts the list shows and searches.</summary>
public sealed class VaultEntry
{
    public VaultEntry(Credential credential, PasswordGroup? group)
    {
        Credential = credential;
        Group = group;
        Name = credential.NameField?.Value ?? "";
        Subtitle = credential.Type switch
        {
            CredentialType.Card => CardNumbers.Mask(credential.Card?.Number) ?? "",
            CredentialType.SshKey => "SSH-ключ",
            CredentialType.Host => Destination(credential.Host),
            _ => credential.Login?.LoginField?.Value ?? ""
        };
        Initial = EntryOrdering.GetInitial(Name);
    }

    public Credential Credential { get; }
    public Guid Id => Credential.Id;
    public PasswordGroup? Group { get; }
    public string Name { get; }
    public string Subtitle { get; }
    public string Initial { get; }

    /// <summary>The same texts the desktop list searches: name, notes and the texts of the entry's type.</summary>
    public IEnumerable<string?> SearchableTexts
    {
        get
        {
            yield return Name;
            yield return Credential.OtherField?.Value;
            switch (Credential.Type)
            {
                case CredentialType.Login:
                    yield return Credential.Login?.LoginField?.Value;
                    yield return Credential.Login?.SiteField?.Value;
                    break;
                case CredentialType.Card:
                    yield return Credential.Card?.Holder;
                    yield return Subtitle;
                    break;
                case CredentialType.Host:
                    yield return Credential.Host?.Hostname;
                    yield return Credential.Host?.Username;
                    break;
            }
        }
    }

    /// <summary><c>user@host</c> with the port when it is not 22.</summary>
    public static string Destination(HostData? host)
    {
        if (host is null || string.IsNullOrWhiteSpace(host.Hostname))
            return "";

        var destination = string.IsNullOrWhiteSpace(host.Username) ? host.Hostname : $"{host.Username}@{host.Hostname}";
        return host.Port is { } port && port != HostData.DefaultPort ? $"{destination}:{port}" : destination;
    }

    /// <summary>The <c>ssh</c> command line for a host entry.</summary>
    public static string SshCommand(HostData host)
    {
        var target = string.IsNullOrWhiteSpace(host.Username) ? host.Hostname : $"{host.Username}@{host.Hostname}";
        return host.Port is { } port && port != HostData.DefaultPort ? $"ssh -p {port} {target}" : $"ssh {target}";
    }
}
