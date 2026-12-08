using CommunityToolkit.Mvvm.ComponentModel;
using Erapkey.Core.Models;
using System.Collections.ObjectModel;

namespace Erapkey.WinUI.ViewModels;

public sealed partial class FieldItem : ObservableObject
{
    public string Name { get; init; } = "";

    [ObservableProperty]
    public partial string Value { get; set; } = "";
}

/// <summary>One entry of the demo vault: the fields every entry has, plus <see cref="Data"/> of its type.</summary>
public sealed partial class EntryViewModel : ObservableObject
{
    public EntryViewModel(EntryData data) => Data = data;

    public Guid Id { get; init; } = Guid.NewGuid();
    public CredentialType Type => Data.Type;

    [ObservableProperty]
    public partial EntryData Data { get; private set; }

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOther))]
    public partial string Other { get; set; } = "";

    [ObservableProperty]
    public partial Guid? GroupId { get; set; }

    [ObservableProperty]
    public partial DateTime LastModifiedTime { get; set; }

    public DateTime CreationTime { get; set; }

    public ObservableCollection<FieldItem> AdditionalFields { get; init; } = [];

    public bool HasOther => !string.IsNullOrWhiteSpace(Other);
    public string Subtitle => string.IsNullOrWhiteSpace(Data.Subtitle) ? "—" : Data.Subtitle;

    /// <summary>The name screen readers announce for the list item.</summary>
    public override string ToString() => Name;

    public EntryViewModel Clone() => new(Data.Clone())
    {
        Id = Id,
        Name = Name,
        Other = Other,
        GroupId = GroupId,
        CreationTime = CreationTime,
        LastModifiedTime = LastModifiedTime,
        AdditionalFields = new(AdditionalFields.Select(f => new FieldItem { Name = f.Name, Value = f.Value }))
    };

    /// <summary>Takes the saved draft's values.</summary>
    public void Apply(EntryViewModel draft)
    {
        Name = draft.Name;
        Other = draft.Other;
        GroupId = draft.GroupId;
        LastModifiedTime = DateTime.UtcNow;
        AdditionalFields.Clear();
        foreach (var field in draft.AdditionalFields)
            AdditionalFields.Add(field);
        Data = draft.Data;
        OnPropertyChanged(nameof(Subtitle));
    }
}
