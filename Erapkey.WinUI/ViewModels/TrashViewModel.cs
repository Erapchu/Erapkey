using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Erapkey.WinUI.Helpers;
using System.Collections.ObjectModel;

namespace Erapkey.WinUI.ViewModels;

public sealed class TrashItem(EntryViewModel entry, DateTime deletedAt)
{
    public EntryViewModel Entry { get; } = entry;
    public DateTime DeletedAt { get; } = deletedAt;
    public string Name => Entry.Name;
    public override string ToString() => Name;

    public string Details
    {
        get
        {
            var left = Math.Max(0, MainViewModel.TrashRetentionDays - (int)(DateTime.UtcNow - DeletedAt).TotalDays);
            return $"{L.Plural(left, "TrashDaysLeft")} · {Entry.Subtitle}";
        }
    }
}

/// <summary>Recently deleted entries, as in the WPF TrashControl.</summary>
public sealed partial class TrashViewModel(MainViewModel main) : ObservableObject
{
    public ObservableCollection<TrashItem> Items { get; } = [];

    public bool HasItems => Items.Count > 0;
    public string CountText => L.Plural(Items.Count, "TrashItemsCount");
    public string Description => L.Format("TrashDescription", MainViewModel.TrashRetentionDays);

    public void Add(EntryViewModel entry, DateTime? deletedAt = null)
    {
        Items.Insert(0, new TrashItem(entry, deletedAt ?? DateTime.UtcNow));
        Changed();
    }

    [RelayCommand]
    private void Restore(TrashItem item)
    {
        Items.Remove(item);
        main.Passwords.Entries.Add(item.Entry);
        main.Passwords.Refresh();
        Changed();
        main.Dialogs.ShowStatus(L.Format("TrashItemRestored", item.Name));
    }

    [RelayCommand]
    private async Task DeleteAsync(TrashItem item)
    {
        if (await main.Dialogs.ConfirmAsync(L.Get("DeleteForeverTitle"),
                L.Format("DeleteForeverConfirmation", item.Name), L.Get("DeleteForever")))
        {
            Items.Remove(item);
            Changed();
        }
    }

    [RelayCommand]
    private void RestoreAll()
    {
        var count = Items.Count;
        foreach (var item in Items)
            main.Passwords.Entries.Add(item.Entry);
        Items.Clear();
        main.Passwords.Refresh();
        Changed();
        main.Dialogs.ShowStatus(L.Plural(count, "TrashItemsRestored"));
    }

    [RelayCommand]
    private async Task EmptyTrashAsync()
    {
        if (await main.Dialogs.ConfirmAsync(L.Get("EmptyTrashTitle"),
                L.Format("EmptyTrashConfirmation", CountText), L.Get("EmptyTrash")))
        {
            Items.Clear();
            Changed();
        }
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(CountText));
    }
}
