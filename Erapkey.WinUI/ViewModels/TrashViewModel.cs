using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Erapkey.WinUI.Helpers;
using Microsoft.Extensions.Logging;
using System.Collections.ObjectModel;

namespace Erapkey.WinUI.ViewModels;

/// <summary>An entry on the "Deleted" page.</summary>
public sealed class TrashItem(EntryViewModel entry, DateTimeOffset purgeAt, DateTimeOffset now)
{
    public EntryViewModel Entry { get; } = entry;

    public Guid Id => Entry.Id;

    public string Name => Entry.Name;

    /// <summary>Whole days until the entry is deleted for good, at least one.</summary>
    public int DaysLeft { get; } = Math.Max(1, (int)Math.Ceiling((purgeAt - now).TotalDays));

    /// <summary>Second line: entry type and days left, for example "Password · 26 days left".</summary>
    public string Details
    {
        get
        {
            var type = Entry.Type switch
            {
                CredentialType.SshKey => L.Get("SshKey"),
                CredentialType.Card => L.Get("Card"),
                CredentialType.Host => L.Get("Host"),
                _ => L.Get("Password")
            };
            return $"{type} · {L.Plural(DaysLeft, "TrashDaysLeft")}";
        }
    }

    public override string ToString() => Name;
}

/// <summary>
/// The "Deleted" page, ported from the WPF TrashViewModel: entries in the trash can be restored or deleted for good;
/// they are deleted for good after <see cref="PasswordVault.TrashRetention"/>.
/// </summary>
public sealed partial class TrashViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly CredentialsCryptoService _vault;
    private readonly ILogger _logger;

    public TrashViewModel(MainViewModel main, CredentialsCryptoService vault, ILogger logger)
    {
        _main = main;
        _vault = vault;
        _logger = logger;
        Items.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasItems));
            OnPropertyChanged(nameof(CountText));
            RestoreAllCommand.NotifyCanExecuteChanged();
            EmptyTrashCommand.NotifyCanExecuteChanged();
        };
    }

    public ObservableCollection<TrashItem> Items { get; } = [];

    public bool HasItems => Items.Count > 0;

    public string CountText => L.Plural(Items.Count, "TrashItemsCount");

    public string Description => L.Format("TrashDescription", MainViewModel.TrashRetentionDays);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand), nameof(DeleteCommand), nameof(RestoreAllCommand), nameof(EmptyTrashCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>Deletes expired entries and shows what is left in the trash.</summary>
    public async Task RefreshAsync()
    {
        try
        {
            if (!IsBusy)
                await _vault.PurgeExpiredTrash();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to purge expired entries from the trash.");
        }
        ShowItems();
    }

    private void ShowItems()
    {
        var now = DateTimeOffset.UtcNow;
        Items.Clear();
        foreach (var item in _vault.TrashedCredentials)
            Items.Add(new TrashItem(new EntryViewModel(item.Credential, null, null), item.PurgeAt, now));
    }

    private bool CanChange(TrashItem? item) => !IsBusy && item != null;

    [RelayCommand(CanExecute = nameof(CanChange))]
    private Task RestoreAsync(TrashItem? item) =>
        ChangeAsync(() => _vault.RestoreFromTrash(new[] { item!.Id }), L.Format("TrashItemRestored", item!.Name));

    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task DeleteAsync(TrashItem? item)
    {
        if (item is null)
            return;
        if (await _main.Dialogs.ConfirmAsync(L.Get("DeleteForeverTitle"), L.Format("DeleteForeverConfirmation", item.Name), L.Get("Delete")))
            await ChangeAsync(() => _vault.DeleteCredentials(new[] { item.Id }), null);
    }

    private bool CanChangeAll() => !IsBusy && Items.Count > 0;

    [RelayCommand(CanExecute = nameof(CanChangeAll))]
    private Task RestoreAllAsync() =>
        ChangeAsync(() => _vault.RestoreFromTrash(Ids()), L.Plural(Items.Count, "TrashItemsRestored"));

    [RelayCommand(CanExecute = nameof(CanChangeAll))]
    private async Task EmptyTrashAsync()
    {
        if (await _main.Dialogs.ConfirmAsync(L.Get("EmptyTrashTitle"), L.Format("EmptyTrashConfirmation", CountText), L.Get("Delete")))
            await ChangeAsync(() => _vault.DeleteCredentials(Ids()), null);
    }

    private List<Guid> Ids() => Items.Select(item => item.Id).ToList();

    private async Task ChangeAsync(Func<Task> change, string? status)
    {
        if (IsBusy)
            return;
        IsBusy = true;
        try
        {
            await change();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to change the trash.");
            _main.Dialogs.ShowStatus(L.Get("SavePasswordVaultFailed"));
            return;
        }
        finally
        {
            IsBusy = false;
        }

        ShowItems();
        // Restored entries are back in the list.
        await _main.Passwords.ReloadAsync();
        if (status != null)
            _main.Dialogs.ShowStatus(status);
    }
}
