using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Erapkey.Core.Localization;
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Erapkey.Desktop.Services;
using Erapkey.Desktop.ViewModels.Dialogs;
using Erapkey.Desktop.Views.Helpers;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

namespace Erapkey.Desktop.ViewModels
{
    /// <summary>
    /// Entries in the trash, which can be restored or deleted for good. <see cref="PasswordsViewModel"/> shows them
    /// in the list of entries when "Deleted" is selected in the sidebar.
    /// Entries left in the trash are deleted for good after <see cref="PasswordVault.TrashRetention"/>.
    /// </summary>
    public partial class TrashViewModel : ObservableObject
    {
        private readonly CredentialsCryptoService _credentialsCryptoService;
        private readonly CredentialViewModelFactory _credentialViewModelFactory;
        private readonly ILogger<TrashViewModel> _logger;

        private Dictionary<Guid, DateTimeOffset> _purgeTimes = [];

        public IReadOnlyList<CredentialViewModel> Items { get; private set; } = [];

        public bool HasItems => Items.Count > 0;

        private string CountText => Plural(Items.Count, "TrashItemsCount");

        public static int RetentionDays => (int)PasswordVault.TrashRetention.TotalDays;

        public string Description => string.Format(LocalizationManager.Instance["TrashDescription"], RetentionDays);

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
        [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
        [NotifyCanExecuteChangedFor(nameof(RestoreAllCommand))]
        [NotifyCanExecuteChangedFor(nameof(EmptyTrashCommand))]
        public partial bool IsBusy { get; private set; }

        /// <summary>Entries were restored or deleted for good: the list of entries has to be reloaded.</summary>
        public event Action Changed;

        public event Action<string, StatusKind> StatusMessageRequested;

        public TrashViewModel(
            CredentialsCryptoService credentialsCryptoService,
            CredentialViewModelFactory credentialViewModelFactory,
            ILogger<TrashViewModel> logger)
        {
            _credentialsCryptoService = credentialsCryptoService;
            _credentialViewModelFactory = credentialViewModelFactory;
            _logger = logger;
            PropertyChangedEventManager.AddHandler(LocalizationManager.Instance, OnLanguageChanged, "Item[]");
        }

        /// <summary>Deletes expired entries and loads what is left in the trash.</summary>
        public async Task RefreshAsync()
        {
            try
            {
                if (!IsBusy)
                    await _credentialsCryptoService.PurgeExpiredTrash();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to purge expired entries from the trash.");
            }

            Reload();
        }

        /// <summary>Loads the entries that are in the trash now.</summary>
        internal void Reload()
        {
            var trashed = _credentialsCryptoService.TrashedCredentials;
            _purgeTimes = trashed.ToDictionary(item => item.Credential.Id, item => item.PurgeAt);
            Items = trashed.Select(item => _credentialViewModelFactory.ProvideNew(item.Credential)).ToList();
            OnPropertyChanged(nameof(Items));
            OnPropertyChanged(nameof(HasItems));
            RestoreCommand.NotifyCanExecuteChanged();
            DeleteCommand.NotifyCanExecuteChanged();
            RestoreAllCommand.NotifyCanExecuteChanged();
            EmptyTrashCommand.NotifyCanExecuteChanged();
        }

        /// <summary>
        /// How long the entry stays in the trash, in whole days and at least one. Null for an entry that is not in the trash.
        /// </summary>
        internal string GetDaysLeftText(CredentialViewModel item) =>
            item != null && _purgeTimes.TryGetValue(item.Model.Id, out var purgeAt)
                ? Plural(Math.Max(1, (int)Math.Ceiling((purgeAt - DateTimeOffset.UtcNow).TotalDays)), "TrashDaysLeft")
                : null;

        private bool CanChange(CredentialViewModel item) => !IsBusy && item != null && _purgeTimes.ContainsKey(item.Model.Id);

        [RelayCommand(CanExecute = nameof(CanChange))]
        private Task Restore(CredentialViewModel item) =>
            ChangeAsync(() => _credentialsCryptoService.RestoreFromTrash([item.Model.Id]),
                string.Format(LocalizationManager.Instance["TrashItemRestored"], item.NameFieldVM.Value));

        [RelayCommand(CanExecute = nameof(CanChange))]
        private async Task Delete(CredentialViewModel item)
        {
            var loc = LocalizationManager.Instance;
            var choice = await MessageDialog.ShowAsync(loc["DeleteForeverTitle"],
                string.Format(loc["DeleteForeverConfirmation"], item.NameFieldVM.Value), MessageDialogButtons.YesNo, "");
            if (choice == DialogChoice.Yes)
                await ChangeAsync(() => _credentialsCryptoService.DeleteCredentials([item.Model.Id]), null);
        }

        private bool CanChangeAll() => !IsBusy && Items.Count > 0;

        [RelayCommand(CanExecute = nameof(CanChangeAll))]
        private Task RestoreAll() =>
            ChangeAsync(() => _credentialsCryptoService.RestoreFromTrash(Ids()),
                Plural(Items.Count, "TrashItemsRestored"));

        [RelayCommand(CanExecute = nameof(CanChangeAll))]
        private async Task EmptyTrash()
        {
            var loc = LocalizationManager.Instance;
            var choice = await MessageDialog.ShowAsync(loc["EmptyTrashTitle"],
                string.Format(loc["EmptyTrashConfirmation"], CountText), MessageDialogButtons.YesNo, "");
            if (choice == DialogChoice.Yes)
                await ChangeAsync(() => _credentialsCryptoService.DeleteCredentials(Ids()), null);
        }

        private List<Guid> Ids() => Items.Select(item => item.Model.Id).ToList();

        private async Task ChangeAsync(Func<Task> change, string status)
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
                StatusMessageRequested?.Invoke(LocalizationManager.Instance["SavePasswordVaultFailed"], StatusKind.Info);
                return;
            }
            finally
            {
                IsBusy = false;
            }

            Changed?.Invoke();
            if (status != null)
                StatusMessageRequested?.Invoke(status, StatusKind.Info);
        }

        private void OnLanguageChanged(object sender, PropertyChangedEventArgs e) => OnPropertyChanged(nameof(Description));

        /// <summary>
        /// Picks the plural form of a counted phrase: <paramref name="key"/> + One, Few or Many.
        /// Russian uses all three; English uses One and Many.
        /// </summary>
        internal static string Plural(int count, string key)
        {
            var form = "Many";
            var culture = LocalizationManager.Instance.Culture;
            if (culture.TwoLetterISOLanguageName == "ru")
            {
                var lastTwo = count % 100;
                var last = count % 10;
                if (last == 1 && lastTwo != 11)
                    form = "One";
                else if (last is >= 2 and <= 4 && lastTwo is < 12 or > 14)
                    form = "Few";
            }
            else if (count == 1)
            {
                form = "One";
            }

            return string.Format(culture, LocalizationManager.Instance[key + form], count);
        }
    }
}
