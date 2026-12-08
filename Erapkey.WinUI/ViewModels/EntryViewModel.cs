using CommunityToolkit.Mvvm.ComponentModel;
using Erapkey.Core.Models;
using System.Collections.ObjectModel;

namespace Erapkey.WinUI.ViewModels;

/// <summary>An additional field of an entry: its name is fixed, its value can be edited.</summary>
public sealed partial class FieldItem(PassField model) : ObservableObject
{
    public PassField Model { get; } = model;

    public string Name => Model.Name ?? "";

    public string Value
    {
        get => Model.Value ?? "";
        set
        {
            if (Model.Value == value)
                return;
            Model.Value = value;
            OnPropertyChanged();
        }
    }
}

/// <summary>
/// A vault entry, ported from the WPF CredentialViewModel: the fields every entry has, over the
/// <see cref="Credential"/> it edits, plus <see cref="Data"/> for its type. A draft is a clone of the entry.
/// </summary>
public sealed partial class EntryViewModel : ObservableObject
{
    public EntryViewModel(Credential model, Guid? groupId, PasswordsViewModel? owner)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));
        GroupId = groupId;
        Owner = owner;
        AdditionalFields = new ObservableCollection<FieldItem>(model.AdditionalFields.Select(f => new FieldItem(f)));
        Data = model.Type switch
        {
            CredentialType.Login => new LoginEntry(model.Login, this),
            CredentialType.SshKey => new SshKeyEntry(model.SshKey, this),
            CredentialType.Card => new CardEntry(model.Card, this),
            CredentialType.Host => new HostEntry(model.Host, this),
            _ => throw new NotSupportedException($"Entry type {model.Type} is not supported.")
        };
        Data.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(EntryData.Subtitle))
                OnPropertyChanged(nameof(Subtitle));
        };
    }

    public Credential Model { get; }

    /// <summary>The list this entry belongs to: host connections, status messages.</summary>
    public PasswordsViewModel? Owner { get; }

    public Guid Id => Model.Id;

    public CredentialType Type => Model.Type;

    public EntryData Data { get; }

    public string Name
    {
        get => Model.NameField.Value ?? "";
        set
        {
            if (Model.NameField.Value == value)
                return;
            Model.NameField.Value = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasName));
        }
    }

    public bool HasName => !string.IsNullOrWhiteSpace(Name);

    /// <summary>Notes.</summary>
    public string Other
    {
        get => Model.OtherField.Value ?? "";
        set
        {
            if (Model.OtherField.Value == value)
                return;
            Model.OtherField.Value = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasOther));
        }
    }

    public bool HasOther => !string.IsNullOrWhiteSpace(Other);

    [ObservableProperty]
    public partial Guid? GroupId { get; set; }

    /// <summary>UTC, as stored.</summary>
    public DateTime LastModifiedTime => Model.LastModifiedTime;

    public DateTime CreationTime => Model.CreationTime;

    public ObservableCollection<FieldItem> AdditionalFields { get; }

    public bool HasAdditionalFields => AdditionalFields.Count > 0;

    public string Subtitle => string.IsNullOrWhiteSpace(Data.Subtitle) ? "—" : Data.Subtitle;

    /// <summary>What the search looks in.</summary>
    public IEnumerable<string> SearchableTexts => new[] { Name, Other }.Concat(Data.SearchableTexts);

    /// <summary>The name screen readers announce for the list item.</summary>
    public override string ToString() => Name;

    /// <summary>A draft to edit: a copy of the entry, saved over it or dropped.</summary>
    public EntryViewModel Clone() => new(Model.Clone(), GroupId, Owner);
}
