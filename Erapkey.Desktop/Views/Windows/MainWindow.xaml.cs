using Erapkey.Core.Models;
using Erapkey.Desktop.Helpers;
using Erapkey.Core.Localization;
using Erapkey.Desktop.Services;
using Erapkey.Desktop.Settings;
using Erapkey.Desktop.ViewModels;
using Erapkey.Desktop.ViewModels.Dialogs;
using Erapkey.Desktop.Views.Controls;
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
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Erapkey.Desktop.Views.Windows
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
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

        public MainWindow(
            MainWindowViewModel mainViewModel,
            AppSettingsService appSettingsService,
            UpdateService updateService)
        {
            InitializeComponent();

            _appSettingsService = appSettingsService;
            _updateService = updateService;

            var windowSettings = _appSettingsService.MainWindowSettings;
            if (windowSettings is not null)
            {
                var windowRect = new Rect(windowSettings.Left, windowSettings.Top, windowSettings.Width, windowSettings.Height);
                if (WindowPositionHelper.CheckIsOnAnyScreen(windowRect))
                {
                    Left = windowSettings.Left;
                    Top = windowSettings.Top;
                    Width = windowSettings.Width;
                    Height = windowSettings.Height;
                }
            }

            mainViewModel.ScrollIntoViewRequired += MainViewModel_ScrollIntoViewRequired;
            mainViewModel.PasswordsVM.StatusMessageRequested += ShowStatusMessage;
            mainViewModel.TrashVM.StatusMessageRequested += ShowStatusMessage;
            mainViewModel.PropertyChanged += ViewModel_PropertyChanged;
            _statusTimer.Tick += StatusTimer_Tick;

            DataContext = mainViewModel;
        }

        /// <summary>Whether an in-window modal can be shown right now.</summary>
        internal bool CanShowModal => IsVisible && WindowState != WindowState.Minimized && ModalHost.CanOpen;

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
            CompleteSettingsTransition();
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
            var leaving = CaptureSettingsPage();
            _settingsPageButton = sourceButton;
            NavigationContent.Content = page;
            SettingsPageTitle.SetBinding(TextBlock.TextProperty, new Binding($"[{titleKey}]")
            {
                Source = LocalizationManager.Instance,
                Mode = BindingMode.OneWay
            });
            SettingsPageBreadcrumb.Visibility = Visibility.Visible;
            AnimateSettingsPage(leaving, forward: true);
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

            var leaving = CaptureSettingsPage();
            CloseSettingsPage();
            AnimateSettingsPage(leaving, forward: false);
            Dispatcher.InvokeAsync(() => sourceButton.Focus(), DispatcherPriority.Loaded);
        }

        private void CloseSettingsPage()
        {
            // Clearing the local value restores the binding to the selected sidebar item.
            NavigationContent.ClearValue(ContentControl.ContentProperty);
            SettingsPageBreadcrumb.Visibility = Visibility.Collapsed;
            _settingsPageButton = null;
        }

        // Settings pages move like Unigram's settings: a 48 px slide and a cross-fade over 150 ms,
        // decelerating as 1 - (1 - t)^3. Forward, the incoming page slides in from the trailing edge
        // on top of the outgoing one; back, the outgoing page slides out to it on top of the list.
        private const double SettingsTransitionDistance = 48;
        private static readonly TimeSpan SettingsTransitionDuration = TimeSpan.FromMilliseconds(150);
        private int _settingsTransitionVersion;

        /// <summary>
        /// Ends a running settings transition and returns a picture of the page shown now, for it to
        /// cross-fade with the next one; null when nothing is to be animated.
        /// </summary>
        private BitmapSource CaptureSettingsPage()
        {
            CompleteSettingsTransition();

            var width = NavigationContent.ActualWidth;
            var height = NavigationContent.ActualHeight;
            if (!IsVisible || !UiAnimations.ShouldAnimate(this) || width < 1 || height < 1)
                return null;

            // A brush over the content's own box, so that the picture lines up with it pixel for pixel.
            var bounds = new Rect(0, 0, width, height);
            var brush = new VisualBrush(NavigationContent)
            {
                Stretch = Stretch.None,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top,
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = bounds
            };
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
                context.DrawRectangle(brush, null, bounds);

            var dpi = VisualTreeHelper.GetDpi(NavigationContent);
            var bitmap = new RenderTargetBitmap(
                (int)Math.Ceiling(width * dpi.DpiScaleX), (int)Math.Ceiling(height * dpi.DpiScaleY),
                dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();

            NavigationSnapshot.Width = width;
            NavigationSnapshot.Height = height;
            return bitmap;
        }

        private void AnimateSettingsPage(BitmapSource leaving, bool forward)
        {
            if (leaving == null)
                return;

            var version = ++_settingsTransitionVersion;
            var easing = new CubicEase { EasingMode = EasingMode.EaseOut };

            DoubleAnimation CreateAnimation(double from, double to) => new(from, to, SettingsTransitionDuration)
            {
                EasingFunction = easing,
                FillBehavior = FillBehavior.HoldEnd
            };

            // The page that moves is the one on top.
            Panel.SetZIndex(NavigationSnapshot, forward ? 0 : 1);
            Panel.SetZIndex(NavigationContent, forward ? 1 : 0);
            NavigationSnapshot.Source = leaving;
            NavigationSnapshot.Visibility = Visibility.Visible;

            var fadeOut = CreateAnimation(1, 0);
            fadeOut.Completed += (_, _) =>
            {
                if (version == _settingsTransitionVersion)
                    CompleteSettingsTransition();
            };

            NavigationContent.BeginAnimation(OpacityProperty, CreateAnimation(0, 1));
            NavigationSnapshot.BeginAnimation(OpacityProperty, fadeOut);
            if (forward)
                NavigationOffset.BeginAnimation(TranslateTransform.XProperty, CreateAnimation(SettingsTransitionDistance, 0));
            else
                NavigationSnapshotOffset.BeginAnimation(TranslateTransform.XProperty, CreateAnimation(0, SettingsTransitionDistance));
        }

        /// <summary>
        /// Brings the incoming settings page to rest and drops the picture of the outgoing one.
        /// </summary>
        private void CompleteSettingsTransition()
        {
            if (NavigationSnapshot.Source == null)
                return;

            _settingsTransitionVersion++;
            NavigationContent.BeginAnimation(OpacityProperty, null);
            NavigationOffset.BeginAnimation(TranslateTransform.XProperty, null);
            NavigationSnapshot.BeginAnimation(OpacityProperty, null);
            NavigationSnapshotOffset.BeginAnimation(TranslateTransform.XProperty, null);
            NavigationSnapshot.Visibility = Visibility.Collapsed;
            NavigationSnapshot.Source = null;
            Panel.SetZIndex(NavigationSnapshot, 0);
            Panel.SetZIndex(NavigationContent, 0);
        }

        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.Property != UiAnimations.IsEnabledProperty || e.NewValue is not false)
                return;

            if (NavigationSnapshot != null)
                CompleteSettingsTransition();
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

        private bool _closingForVaultLock;

        internal void SelectCredential(Guid id) => ViewModel?.SelectCredential(id);

        internal void CloseForVaultLock()
        {
            _closingForVaultLock = true;
            Close();
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_closingForVaultLock)
                return;

            //TODO: Shutdown process on main window close or hide window and cancel depend on settings
            Hide();
            ShowInTaskbar = false;
            e.Cancel = true;
        }

        private void Window_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is bool visibility && visibility && ViewModel.SelectedNavigationItem?.Content is PasswordsControl passwordsControl)
            {
                Application.Current.Dispatcher.InvokeAsync(() => passwordsControl.SearchTextBox.Focus());
            }
        }

        private void Window_Closed(object sender, EventArgs e)
        {
            ModalHost.Dismiss();
            _statusTimer.Stop();
            ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
            ViewModel.PasswordsVM.StatusMessageRequested -= ShowStatusMessage;
            ViewModel.TrashVM.StatusMessageRequested -= ShowStatusMessage;

            var saveRequired = false;
            if (ViewModel.SettingsVM.Language != _appSettingsService.Language)
            {
                _appSettingsService.Language = ViewModel.SettingsVM.Language;
                saveRequired = true;
            }

            if (ViewModel.SettingsVM.ThemeMode != _appSettingsService.ThemeMode)
            {
                _appSettingsService.ThemeMode = ViewModel.SettingsVM.ThemeMode;
                saveRequired = true;
            }

            if (ViewModel.PasswordsVM.Sort != _appSettingsService.Sort)
            {
                _appSettingsService.Sort = ViewModel.PasswordsVM.Sort;
                saveRequired = true;
            }

            if (ViewModel.PasswordsVM.Order != _appSettingsService.Order)
            {
                _appSettingsService.Order = ViewModel.PasswordsVM.Order;
                saveRequired = true;
            }

            var detailsPaneRatio = ViewModel.PasswordsVM.DetailsPaneRatio;
            if (detailsPaneRatio != _appSettingsService.DetailsPaneRatio)
            {
                _appSettingsService.DetailsPaneRatio = detailsPaneRatio;
                saveRequired = true;
            }

            // Avoid minimized state
            if (WindowState != WindowState.Minimized)
            {
                var currentWindowSettings = new WindowSettings()
                {
                    Left = Left,
                    Top = Top,
                    Width = Width,
                    Height = Height,
                    WindowState = WindowState
                };
                if (!currentWindowSettings.Equals(_appSettingsService.MainWindowSettings))
                {
                    _appSettingsService.MainWindowSettings = currentWindowSettings;
                    saveRequired = true;
                }
            }

            if (saveRequired)
            {
                // Save settings and wait to avoid file corruptions
                _appSettingsService.Save().Wait();
            }
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            WindowState = _appSettingsService.MainWindowSettings?.WindowState ?? WindowState.Normal;
        }
    }
}
