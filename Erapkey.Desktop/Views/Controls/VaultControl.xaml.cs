using Erapkey.Core.Models;
using Erapkey.Desktop.Helpers;
using Erapkey.Core.Localization;
using Erapkey.Desktop.Services;
using Erapkey.Core.Settings;
using Erapkey.Desktop.ViewModels;
using Erapkey.Desktop.ViewModels.Dialogs;
using Erapkey.Desktop.Views.Helpers;
using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Erapkey.Windows.Updates;

namespace Erapkey.Desktop.Views.Controls
{
    /// <summary>
    /// The unlocked vault inside <see cref="Windows.MainWindow"/>: the sidebar, its pages and the in-window dialogs.
    /// Created for each unlock and dropped when the vault locks.
    /// </summary>
    public partial class VaultControl : UserControl
    {
        private readonly AppSettingsService _appSettingsService;
        private readonly UpdateService _updateService;
        private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(3) };
        private CloudSyncControl _cloudSyncControl;
        private SecurityControl _securityControl;
        private AppearanceControl _appearanceControl;
        private AboutControl _aboutControl;
        private Button _settingsPageButton;

        private MainWindowViewModel ViewModel => DataContext as MainWindowViewModel;

        public VaultControl(
            MainWindowViewModel mainViewModel,
            AppSettingsService appSettingsService,
            UpdateService updateService)
        {
            InitializeComponent();

            _appSettingsService = appSettingsService;
            _updateService = updateService;

            mainViewModel.ScrollIntoViewRequired += MainViewModel_ScrollIntoViewRequired;
            mainViewModel.PasswordsVM.StatusMessageRequested += ShowStatusMessage;
            mainViewModel.TrashVM.StatusMessageRequested += ShowStatusMessage;
            mainViewModel.PropertyChanged += ViewModel_PropertyChanged;
            _statusTimer.Tick += StatusTimer_Tick;

            DataContext = mainViewModel;
        }

        /// <summary>Whether an in-window modal can be shown right now.</summary>
        internal bool CanShowModal =>
            IsVisible && Window.GetWindow(this) is { WindowState: not WindowState.Minimized } && ModalHost.CanOpen;

        internal Task ShowDialogAsync(IModalDialog dialog, FrameworkElement focusReturn = null) =>
            ModalHost.ShowDialogAsync(dialog, focusReturn);

        internal Task<DialogChoice> ShowMessageAsync(MessageDialogViewModel viewModel, FrameworkElement focusReturn = null) =>
            ModalHost.ShowMessageAsync(viewModel, focusReturn);

        internal void ShowCredentialEditor(CredentialsDetailsControl card, Decorator anchor, Button source, PasswordsViewModel viewModel) =>
            ModalHost.OpenForEdit(card, anchor, source, viewModel);

        internal Task ShowNewCredentialEditorAsync(CredentialsDetailsControl details, Button source, PasswordsViewModel viewModel,
            CredentialType type) =>
            ModalHost.OpenForAddAsync(details, source, viewModel, type);

        internal void ShowCredentialDeletion(CredentialsDetailsControl details, Decorator anchor, Button source, PasswordsViewModel viewModel) =>
            ModalHost.OpenForDelete(details, anchor, source, viewModel);

        private void ViewModel_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(MainWindowViewModel.SelectedNavigationItem))
                return;

            ModalHost.Dismiss();
            if (_settingsPageButton != null)
                CloseSettingsPage();

            var showSettings = ViewModel.SelectedNavigationItem == ViewModel.SettingsNavigation;
            var pageChanged = showSettings != (SettingsHeader.Visibility == Visibility.Visible);
            SettingsHeader.Visibility = showSettings ? Visibility.Visible : Visibility.Collapsed;
            PasswordsHeading.Visibility = showSettings ? Visibility.Collapsed : Visibility.Visible;

            if (pageChanged && IsVisible && UiAnimations.ShouldAnimate(this))
                AnimateNavigation(new Vector(0, 8), 0.85, TimeSpan.FromMilliseconds(160));
        }

        private async void AddGroup_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel.PasswordsVM.IsSavingGroups)
                return;

            var dialog = new PasswordGroupDialog();
            await ModalHost.ShowDialogAsync(dialog, sender as FrameworkElement);
            if (dialog.Group != null)
                await ViewModel.AddGroupAsync(dialog.Group);
        }

        /// <summary>The group's "..." button that opened the context menu holding <paramref name="menuItem"/>.</summary>
        private static FrameworkElement GetMenuButton(FrameworkElement menuItem) =>
            (menuItem.Parent as ContextMenu)?.PlacementTarget as FrameworkElement;

        private void GroupMenu_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { ContextMenu: { } menu } button)
            {
                menu.PlacementTarget = button;
                menu.IsOpen = true;
            }
        }

        private async void EditGroup_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel.PasswordsVM.IsSavingGroups ||
                sender is not MenuItem { DataContext: NavigationItemViewModel { Group: { } group } item } menuItem)
                return;

            var dialog = new PasswordGroupDialog(group);
            await ModalHost.ShowDialogAsync(dialog, GetMenuButton(menuItem));
            if (dialog.Group != null)
                await ViewModel.EditGroupAsync(item, dialog.Group);
        }

        private async void DeleteGroup_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel.PasswordsVM.IsSavingGroups ||
                sender is not FrameworkElement { DataContext: NavigationItemViewModel { Group: { } group } item } menuItem)
                return;

            var menuButton = GetMenuButton(menuItem);
            var loc = LocalizationManager.Instance;
            var choice = await MessageDialog.ShowAsync(loc["DeletePasswordGroup"],
                string.Format(loc["DeletePasswordGroupConfirmation"], group.Name), MessageDialogButtons.YesNo, "\uE74D", menuButton);
            if (choice == DialogChoice.Yes)
                await ViewModel.DeleteGroupAsync(item);
        }

        private void Group_DragOver(object sender, DragEventArgs e)
        {
            var row = (Border)sender;
            var canMove = TryGetGroupDrop(row, e, out _, out _);
            e.Effects = canMove ? DragDropEffects.Move : DragDropEffects.None;
            if (canMove)
                row.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
            else
                row.ClearValue(Border.BackgroundProperty);
            e.Handled = true;
        }

        private void Group_DragLeave(object sender, DragEventArgs e) => ((Border)sender).ClearValue(Border.BackgroundProperty);

        private async void Group_Drop(object sender, DragEventArgs e)
        {
            var row = (Border)sender;
            row.ClearValue(Border.BackgroundProperty);
            e.Handled = true;
            var canMove = TryGetGroupDrop(row, e, out var credentialIds, out var groupId);
            e.Effects = canMove ? DragDropEffects.Move : DragDropEffects.None;
            if (canMove)
                await ViewModel.PasswordsVM.MoveToGroupAsync(credentialIds, groupId);
        }

        private bool TryGetGroupDrop(Border row, DragEventArgs e, out Guid[] credentialIds, out Guid? groupId)
        {
            credentialIds = e.Data.GetData(PasswordsControl.CredentialDragFormat, false) as Guid[];
            groupId = (row.DataContext as NavigationItemViewModel)?.Group?.Id;
            return e.AllowedEffects.HasFlag(DragDropEffects.Move) &&
                credentialIds != null && ViewModel.PasswordsVM.CanMoveToGroup(credentialIds, groupId);
        }

        private void OpenCloudSync_Executed(object sender, ExecutedRoutedEventArgs e)
        {
            if (NavigationContent.Content is not SettingsControl settings)
                return;

            _cloudSyncControl ??= new CloudSyncControl { DataContext = ViewModel.CloudSyncVM };
            OpenSettingsPage(_cloudSyncControl, settings.CloudSyncButton, "CloudSync");
        }

        private void OpenSecurity_Executed(object sender, ExecutedRoutedEventArgs e)
        {
            if (NavigationContent.Content is not SettingsControl settings)
                return;

            _securityControl ??= new SecurityControl { DataContext = ViewModel.SettingsVM };
            OpenSettingsPage(_securityControl, settings.SecurityButton, "Security");
        }

        private void OpenAppearance_Executed(object sender, ExecutedRoutedEventArgs e)
        {
            if (NavigationContent.Content is not SettingsControl settings)
                return;

            _appearanceControl ??= new AppearanceControl { DataContext = ViewModel.SettingsVM };
            OpenSettingsPage(_appearanceControl, settings.AppearanceButton, "Appearance");
        }

        private void OpenAbout_Executed(object sender, ExecutedRoutedEventArgs e)
        {
            if (NavigationContent.Content is not SettingsControl settings)
                return;

            _aboutControl ??= new AboutControl { DataContext = _updateService };
            OpenSettingsPage(_aboutControl, settings.AboutButton, "About");
        }

        private void OpenSettingsPage(UserControl page, Button sourceButton, string titleKey)
        {
            _settingsPageButton = sourceButton;
            NavigationContent.Content = page;
            SettingsPageTitle.SetBinding(TextBlock.TextProperty, new Binding($"[{titleKey}]")
            {
                Source = LocalizationManager.Instance,
                Mode = BindingMode.OneWay
            });
            SettingsPageBreadcrumb.Visibility = Visibility.Visible;
            AnimateSettingsPage(64);
            Dispatcher.InvokeAsync(() => SettingsBreadcrumbButton.Focus(), DispatcherPriority.Loaded);
        }

        protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseDown(e);

            if (e.ChangedButton == MouseButton.XButton1 && _settingsPageButton != null && !ModalHost.IsShown)
            {
                e.Handled = true;
                ReturnToSettings();
            }
        }

        private void SettingsBreadcrumbButton_Click(object sender, RoutedEventArgs e) => ReturnToSettings();

        private void ReturnToSettings()
        {
            var sourceButton = _settingsPageButton;
            if (sourceButton == null)
                return;

            CloseSettingsPage();
            AnimateSettingsPage(-64);
            Dispatcher.InvokeAsync(() => sourceButton.Focus(), DispatcherPriority.Loaded);
        }

        private void CloseSettingsPage()
        {
            // Clearing the local value restores the binding to the selected sidebar item.
            NavigationContent.ClearValue(ContentControl.ContentProperty);
            SettingsPageBreadcrumb.Visibility = Visibility.Collapsed;
            _settingsPageButton = null;
        }

        private void AnimateSettingsPage(double horizontalOffset)
        {
            if (IsVisible && UiAnimations.ShouldAnimate(this))
                AnimateNavigation(new Vector(horizontalOffset, 0), 0, TimeSpan.FromMilliseconds(250));
        }

        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.Property != UiAnimations.IsEnabledProperty || e.NewValue is not false)
                return;

            NavigationContent?.BeginAnimation(OpacityProperty, null);
            NavigationOffset?.BeginAnimation(TranslateTransform.XProperty, null);
            NavigationOffset?.BeginAnimation(TranslateTransform.YProperty, null);
        }

        private void AnimateNavigation(Vector offset, double initialOpacity, TimeSpan duration)
        {
            var easing = new QuadraticEase { EasingMode = EasingMode.EaseOut };

            DoubleAnimation CreateAnimation(double from, double to) => new(from, to, duration)
            {
                EasingFunction = easing,
                FillBehavior = FillBehavior.Stop
            };

            NavigationContent.BeginAnimation(OpacityProperty, CreateAnimation(initialOpacity, 1));
            NavigationOffset.BeginAnimation(TranslateTransform.XProperty, offset.X == 0 ? null : CreateAnimation(offset.X, 0));
            NavigationOffset.BeginAnimation(TranslateTransform.YProperty, offset.Y == 0 ? null : CreateAnimation(offset.Y, 0));
        }

        private void MainViewModel_ScrollIntoViewRequired(CredentialViewModel credVM)
        {
            if (ViewModel.SelectedNavigationItem?.Content is PasswordsControl passwordsControl)
                passwordsControl.CredentialsListBox.ScrollIntoView(credVM);
        }

        private void ShowStatusMessage(string message)
        {
            StatusText.Text = message;
            StatusBanner.Visibility = Visibility.Visible;
            _statusTimer.Stop();
            _statusTimer.Start();
        }

        private void StatusTimer_Tick(object sender, EventArgs e)
        {
            _statusTimer.Stop();
            StatusBanner.Visibility = Visibility.Collapsed;
        }

        internal void SelectCredential(Guid id) => ViewModel?.SelectCredential(id);

        /// <summary>Closes the dialogs and detaches from the view models when the vault locks.</summary>
        internal void CloseForVaultLock()
        {
            ModalHost.Dismiss();
            _statusTimer.Stop();
            ViewModel.ScrollIntoViewRequired -= MainViewModel_ScrollIntoViewRequired;
            ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
            ViewModel.PasswordsVM.StatusMessageRequested -= ShowStatusMessage;
            ViewModel.TrashVM.StatusMessageRequested -= ShowStatusMessage;
        }

        /// <summary>
        /// Copies what the user changed here (language, theme, sort, pane widths) to the settings, without writing the file.
        /// </summary>
        /// <returns>Whether anything changed.</returns>
        internal bool CaptureSettings()
        {
            var changed = false;
            if (ViewModel.SettingsVM.Language != _appSettingsService.Language)
            {
                _appSettingsService.Language = ViewModel.SettingsVM.Language;
                changed = true;
            }

            if (ViewModel.SettingsVM.ThemeMode != _appSettingsService.ThemeMode)
            {
                _appSettingsService.ThemeMode = ViewModel.SettingsVM.ThemeMode;
                changed = true;
            }

            if (ViewModel.PasswordsVM.Sort != _appSettingsService.Sort)
            {
                _appSettingsService.Sort = ViewModel.PasswordsVM.Sort;
                changed = true;
            }

            if (ViewModel.PasswordsVM.Order != _appSettingsService.Order)
            {
                _appSettingsService.Order = ViewModel.PasswordsVM.Order;
                changed = true;
            }

            var detailsPaneRatio = ViewModel.PasswordsVM.DetailsPaneRatio;
            if (detailsPaneRatio != _appSettingsService.DetailsPaneRatio)
            {
                _appSettingsService.DetailsPaneRatio = detailsPaneRatio;
                changed = true;
            }

            return changed;
        }

        private void VaultControl_Loaded(object sender, RoutedEventArgs e)
        {
            // Once per unlock: Loaded can come again, and loading selects the first page.
            Loaded -= VaultControl_Loaded;
            ViewModel.LoadingCommand.Execute(null);
        }

        private void VaultControl_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is true && ViewModel?.SelectedNavigationItem?.Content is PasswordsControl passwordsControl)
                Dispatcher.InvokeAsync(() => passwordsControl.SearchTextBox.Focus());
        }
    }
}
