using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Erapkey.WinUI;

internal sealed class ShellWindow : Window
{
    private static readonly (string Name, string Icon, CredentialType? Type)[] Categories =
        [("All items", "\uE8B7", null), ("Passwords", "\uE72E", CredentialType.Login),
         ("SSH keys", "\uE8D7", CredentialType.SshKey), ("Credit cards", "\uE8C7", CredentialType.Card),
         ("SSH hosts", "\uE756", CredentialType.Host)];
    private readonly PreviewVault? _vault;
    private readonly List<Credential> _samples = [];
    private readonly Grid _root = new();
    private readonly Grid _workspace = new();
    private readonly ContentControl _details = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly ListView _list = new() { SelectionMode = ListViewSelectionMode.Single };
    private readonly NavigationView _nav = new();
    private readonly StackPanel _compactMenu = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly TextBox _search = new() { PlaceholderText = "Search items" };
    private readonly TextBlock _count = new();
    private readonly TextBlock _listTitle = new();
    private readonly Button _new = new() { Content = "+ New login" };
    private readonly DispatcherTimer _totpTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _refreshing, _busy, _locked, _compact, _detailOpen, _editing;
    private int _category;
    private Guid? _selected;

    public ShellWindow(string[] args)
    {
        var demo = args.Contains("--preview");
        if (demo) _samples.AddRange(SampleEntries.Create());
        else _vault = new PreviewVault(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Erapkey.WinUI.Preview"));

        Title = "Erapkey · WinUI preview";
        SystemBackdrop = new MicaBackdrop();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1110, 760));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
            presenter.PreferredMinimumWidth = 440;
        Content = _root;
        _root.SizeChanged += (_, _) => Arrange();
        Closed += (_, _) => _totpTimer.Stop();
        BuildWorkspace();
        if (!demo || args.Contains("--unlock")) ShowUnlock();
        else
        {
            ShowWorkspace();
            if (args.Contains("--editor")) _details.Loaded += OpenDemoEditor;
        }
    }

    private async void OpenDemoEditor(object sender, RoutedEventArgs args)
    {
        _details.Loaded -= OpenDemoEditor;
        if (SelectedEntry() is { Login: not null } entry) await ShowEditor(entry);
    }

    private void BuildWorkspace()
    {
        _workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(198) });
        _workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(312) });
        _workspace.ColumnDefinitions.Add(new ColumnDefinition());

        _nav.PaneDisplayMode = NavigationViewPaneDisplayMode.Left;
        _nav.OpenPaneLength = 198;
        _nav.IsPaneToggleButtonVisible = false;
        _nav.IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed;
        _nav.IsSettingsVisible = false;
        _nav.PaneHeader = new TextBlock { Text = "Erapkey", FontSize = 23, Margin = new Thickness(14, 14, 0, 12) };
        _nav.PaneFooter = Button("Lock vault", async () => await LockAsync());
        foreach (var (name, glyph, _) in Categories)
            _nav.MenuItems.Add(new NavigationViewItem { Content = name, Icon = new FontIcon { Glyph = glyph } });
        _nav.SelectedItem = _nav.MenuItems[0];
        _nav.SelectionChanged += (_, e) =>
        {
            var index = _nav.MenuItems.IndexOf(e.SelectedItem);
            if (index < 0 || _locked) return;
            _category = index;
            _detailOpen = false;
            RefreshList();
            Arrange();
        };

        var listPane = new Grid { Padding = new Thickness(16), RowSpacing = 8 };
        for (var i = 0; i < 5; i++) listPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        listPane.RowDefinitions[4].Height = new GridLength(1, GridUnitType.Star);
        _listTitle.FontSize = 22;
        _listTitle.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        var listHeader = new StackPanel { Spacing = 3 };
        listHeader.Children.Add(_listTitle);
        listHeader.Children.Add(_count);
        var compactCategories = new ComboBox { ItemsSource = Categories.Select(c => c.Name).ToArray(), SelectedIndex = 0 };
        compactCategories.SelectionChanged += (_, _) =>
        {
            if (!_locked && compactCategories.SelectedIndex >= 0)
                _nav.SelectedItem = _nav.MenuItems[compactCategories.SelectedIndex];
        };
        _nav.SelectionChanged += (_, _) => compactCategories.SelectedIndex = _category;
        _compactMenu.Children.Add(compactCategories);
        _compactMenu.Children.Add(Button("Lock vault", async () => await LockAsync()));
        Put(listPane, listHeader, row: 0);
        Put(listPane, _compactMenu, row: 1);
        Put(listPane, _search, row: 2);
        Put(listPane, _new, row: 3);
        Put(listPane, _list, row: 4);
        _list.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        _search.TextChanged += (_, _) => { if (!_locked) RefreshList(); };
        _new.Click += async (_, _) => await ShowEditor(null);
        _list.SelectionChanged += (_, _) =>
        {
            if (_refreshing || _locked || _editing) return;
            _selected = (_list.SelectedItem as ListViewItem)?.Tag as Guid?;
            _detailOpen = _selected.HasValue;
            ShowDetails();
            Arrange();
        };
        var detailSurface = new Border
        {
            CornerRadius = new CornerRadius(8, 0, 0, 0),
            BorderThickness = new Thickness(1, 1, 0, 0),
            Child = _details
        };
        Theme(detailSurface, Border.BackgroundProperty, "ApplicationPageBackgroundThemeBrush");
        Theme(detailSurface, Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        var listSurface = new Border { Child = listPane };
        Theme(listSurface, Border.BackgroundProperty, "LayerFillColorDefaultBrush");
        Put(_workspace, _nav, column: 0);
        Put(_workspace, listSurface, column: 1);
        Put(_workspace, detailSurface, column: 2);

        _totpTimer.Tick += (_, _) => _updateTotp?.Invoke();
    }

    private void ShowUnlock(string? status = null)
    {
        _locked = true;
        _totpTimer.Stop();
        _updateTotp = null;
        _selected = null;
        _refreshing = true;
        _list.Items.Clear();
        _search.Text = "";
        _refreshing = false;
        _details.Content = null;
        _root.Children.Clear();
        var create = _vault is { Exists: false };
        var master = new PasswordBox { Header = "Master password" };
        var confirm = new PasswordBox { Header = "Confirm master password" };
        var notice = Text(status ?? "", 13);
        var form = new StackPanel { Spacing = 14 };
        form.Children.Add(new FontIcon { Glyph = "\uE72E", FontSize = 28, HorizontalAlignment = HorizontalAlignment.Left });
        form.Children.Add(Heading(create ? "Create a test vault" : "Unlock vault"));
        form.Children.Add(Text(create ? "This preview uses a separate vault. Don’t use real passwords." :
            "Enter the master password for your preview vault.", 14));
        form.Children.Add(master);
        if (create) form.Children.Add(confirm);
        var action = new Button { Content = create ? "Create vault" : "Unlock" };
        action.Click += async (_, _) => await Unlock();
        Accent(action);
        action.IsEnabled = _vault is not null;
        form.Children.Add(action);
        form.Children.Add(notice);
        var panel = Card(form);
        panel.MaxWidth = 380;
        panel.MinWidth = 260;
        panel.HorizontalAlignment = HorizontalAlignment.Center;
        panel.VerticalAlignment = VerticalAlignment.Center;
        var scroll = new ScrollViewer { Content = panel, Padding = new Thickness(20) };
        _root.Children.Add(scroll);
        master.Loaded += (_, _) => master.Focus(FocusState.Programmatic);
        master.KeyDown += async (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) await Unlock(); };
        confirm.KeyDown += async (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) await Unlock(); };

        async Task Unlock()
        {
            if (_busy || _vault is null) return;
            var password = master.Password;
            if (password.Length == 0 || create && password.Length < 8)
            {
                notice.Text = create ? "Use at least eight characters." : "Enter the master password.";
                return;
            }
            if (create && !string.Equals(password, confirm.Password, StringComparison.Ordinal))
            {
                notice.Text = "The passwords don’t match.";
                return;
            }
            _busy = true;
            master.IsEnabled = confirm.IsEnabled = action.IsEnabled = false;
            master.Password = confirm.Password = "";
            notice.Text = create ? "Creating vault…" : "Unlocking…";
            try
            {
                var result = await _vault.UnlockAsync(password, create);
                if (result == CredentialLoadResult.Loaded) ShowWorkspace();
                else notice.Text = result == CredentialLoadResult.NewerVersion
                    ? "This vault needs a newer version of Erapkey." : "Could not unlock this vault.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                notice.Text = "Could not access the separate preview vault.";
            }
            finally
            {
                _busy = false;
                master.IsEnabled = confirm.IsEnabled = action.IsEnabled = true;
            }
        }
    }

    private void ShowWorkspace()
    {
        _locked = false;
        _root.Children.Clear();
        _root.Children.Add(_workspace);
        _detailOpen = false;
        Arrange();
        RefreshList();
    }

    private async Task LockAsync()
    {
        if (_locked || _busy) return;
        _busy = true;
        _workspace.IsHitTestVisible = false;
        try
        {
            if (_vault is not null) await _vault.LockAsync();
            ShowUnlock();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await new ContentDialog { XamlRoot = _root.XamlRoot, Title = "Could not lock the vault",
                CloseButtonText = "OK" }.ShowAsync();
        }
        finally
        {
            _busy = false;
            _workspace.IsHitTestVisible = true;
        }
    }

    private IEnumerable<Credential> Entries => _vault?.Credentials ?? _samples;
    private Credential? SelectedEntry() => Entries.FirstOrDefault(c => c.Id == _selected);

    private void RefreshList()
    {
        var (label, _, type) = Categories[_category];
        var query = _search.Text.Trim();
        var rows = Entries.Where(c => (type is null || c.Type == type) &&
            (query.Length == 0 || Contains(c.NameField.Value, query) ||
            Contains(c.Login?.LoginField.Value, query) || Contains(c.Login?.SiteField.Value, query)))
            .OrderBy(c => c.NameField.Value, StringComparer.CurrentCultureIgnoreCase).ToArray();
        _listTitle.Text = label;
        _count.Text = $"{rows.Length:N0} {(rows.Length == 1 ? "item" : "items")}";
        _refreshing = true;
        _list.Items.Clear();
        ListViewItem? selected = null;
        foreach (var entry in rows)
        {
            var content = new StackPanel { Spacing = 3 };
            var title = Text(Name(entry), 14);
            title.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.TextWrapping = TextWrapping.NoWrap;
            var subtitle = Text(entry.Login?.LoginField.Value is { Length: > 0 } account ? account : entry.Type.ToString(), 12);
            subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
            subtitle.TextWrapping = TextWrapping.NoWrap;
            content.Children.Add(title);
            content.Children.Add(subtitle);
            var row = new ListViewItem { Content = content, Tag = entry.Id, Padding = new Thickness(12, 8, 12, 8) };
            _list.Items.Add(row);
            if (entry.Id == _selected) selected = row;
        }
        if (!_compact && selected is null && _list.Items.Count != 0) selected = (ListViewItem)_list.Items[0];
        _list.SelectedItem = selected;
        _selected = selected?.Tag as Guid?;
        _refreshing = false;
        if (!_editing) ShowDetails();
    }

    private Action? _updateTotp;
    private void ShowDetails()
    {
        _totpTimer.Stop();
        _updateTotp = null;
        var stack = new StackPanel { Spacing = 16, Margin = new Thickness(24) };
        if (_compact)
            stack.Children.Add(Button("‹ Back to items", () =>
            {
                _detailOpen = false;
                _selected = null;
                RefreshList();
                Arrange();
                return Task.CompletedTask;
            }));
        if (SelectedEntry() is not { } entry)
        {
            stack.Children.Add(Heading("Select an item"));
            stack.Children.Add(Text("Choose a record to see its details.", 14));
        }
        else
        {
            stack.Children.Add(Text(entry.Type == CredentialType.Login ? "PASSWORD" : entry.Type.ToString(), 12));
            stack.Children.Add(Heading(Name(entry)));
            if (entry.Login is { } login)
            {
                stack.Children.Add(Button("Edit login", () => ShowEditor(entry)));
                var fields = new StackPanel { Spacing = 14 };
                fields.Children.Add(Field("Username", login.LoginField.Value));
                fields.Children.Add(Field("Password", string.IsNullOrEmpty(login.PasswordField.Value) ? null : "••••••••••••"));
                fields.Children.Add(Field("Website", login.SiteField.Value));
                stack.Children.Add(Card(fields));
                if (login.Totp is { } totp)
                {
                    var value = Text("", 21);
                    stack.Children.Add(Card(Field("One-time code", value)));
                    _updateTotp = () => value.Text = Erapkey.Core.Services.TotpService.TryGetCode(
                        totp, DateTime.UtcNow, out var code, out var seconds) ? $"{code}  ·  {seconds}s" : "Not available";
                    _updateTotp();
                    _totpTimer.Start();
                }
            }
            if (!string.IsNullOrWhiteSpace(entry.OtherField.Value))
                stack.Children.Add(Card(Field("Notes", entry.OtherField.Value)));
        }
        _details.Content = new ScrollViewer { Content = stack };
        _details.ContentTransitions = new TransitionCollection { new EntranceThemeTransition { FromVerticalOffset = 12 } };
    }

    private async Task ShowEditor(Credential? original)
    {
        if (_locked || _busy || _editing || _root.XamlRoot is null) return;
        _editing = true;
        var name = new TextBox { Header = "Name", Text = original?.NameField.Value ?? "" };
        var user = new TextBox { Header = "Username", Text = original?.Login?.LoginField.Value ?? "" };
        var password = new PasswordBox { Header = "Password", Password = original?.Login?.PasswordField.Value ?? "" };
        var website = new TextBox { Header = "Website", Text = original?.Login?.SiteField.Value ?? "" };
        var notes = new TextBox { Header = "Notes", Text = original?.OtherField.Value ?? "", AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap, MinHeight = 62, MaxHeight = 140 };
        var notice = Text("", 13);
        var fields = new StackPanel { Spacing = 12, MinWidth = 320 };
        foreach (var el in new UIElement[] { name, user, password, website, notes, notice }) fields.Children.Add(el);
        var dialog = new ContentDialog
        {
            Title = original is null ? "New login" : "Edit login",
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = _root.XamlRoot,
            Content = new ScrollViewer { Content = fields, MaxHeight = 415 }
        };
        dialog.PrimaryButtonClick += async (_, e) =>
        {
            var enteredName = name.Text.Trim();
            if (enteredName.Length == 0)
            {
                e.Cancel = true;
                notice.Text = "Enter a name for this login.";
                name.Focus(FocusState.Programmatic);
                return;
            }
            var deferral = e.GetDeferral();
            try
            {
                var entry = original?.Clone() ?? Credential.CreateNew(CredentialType.Login);
                entry.NameField.Value = enteredName;
                entry.Login.LoginField.Value = user.Text.Trim();
                entry.Login.PasswordField.Value = password.Password;
                entry.Login.SiteField.Value = website.Text.Trim();
                entry.OtherField.Value = notes.Text;
                entry.LastModifiedTime = DateTime.UtcNow;
                if (_vault is not null) await _vault.SaveAsync(entry, original is not null);
                else
                {
                    if (original is not null) _samples.Remove(original);
                    _samples.Add(entry);
                }
                _selected = entry.Id;
                _detailOpen = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                e.Cancel = true;
                notice.Text = "Could not save this login.";
            }
            finally { deferral.Complete(); }
        };
        try
        {
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                if (_category != 0 && Categories[_category].Type != CredentialType.Login)
                {
                    _category = 0;
                    _nav.SelectedItem = _nav.MenuItems[0];
                    _detailOpen = true;
                }
                _search.Text = "";
            }
        }
        finally
        {
            password.Password = "";
            _editing = false;
            RefreshList();
            Arrange();
        }
    }

    private void Arrange()
    {
        if (_locked) return;
        var compact = _root.ActualWidth is > 0 and < 840;
        if (_compact != compact)
        {
            _compact = compact;
            _detailOpen = false;
            if (!_editing) RefreshList();
        }
        _nav.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        _compactMenu.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        _workspace.ColumnDefinitions[0].Width = new GridLength(compact ? 0 : 198);
        _workspace.ColumnDefinitions[1].Width = new GridLength(compact ? 0 : 312);
        var list = (FrameworkElement)_workspace.Children[1];
        var detail = (FrameworkElement)_workspace.Children[2];
        Grid.SetColumn(list, compact ? 2 : 1);
        list.Visibility = !compact || !_detailOpen ? Visibility.Visible : Visibility.Collapsed;
        detail.Visibility = !compact || _detailOpen ? Visibility.Visible : Visibility.Collapsed;
    }

    private static bool Contains(string? text, string value) =>
        text?.Contains(value, StringComparison.OrdinalIgnoreCase) == true;
    private static string Name(Credential c) => string.IsNullOrWhiteSpace(c.NameField.Value) ? "Untitled" : c.NameField.Value;
    private static TextBlock Text(string text, double size) => new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
    private static TextBlock Heading(string text)
    {
        var element = Text(text, 28);
        element.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        return element;
    }

    private static StackPanel Field(string label, string? value) => Field(label,
        Text(string.IsNullOrWhiteSpace(value) ? "Not set" : value, 15));

    private static StackPanel Field(string label, TextBlock value)
    {
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(Text(label, 12));
        stack.Children.Add(value);
        return stack;
    }

    private static Border Card(UIElement content)
    {
        var card = new Border { Child = content, Padding = new Thickness(18), CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1) };
        Theme(card, Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        Theme(card, Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        return card;
    }

    private static void Theme(FrameworkElement element, DependencyProperty property, string key)
    {
        // Theme lookup happens against the active WinUI dictionary, not a hardcoded light/dark palette.
        element.Loaded += (_, _) => Apply();
        element.ActualThemeChanged += (_, _) => Apply();
        void Apply()
        {
            var resources = Application.Current.Resources;
            if (resources.TryGetValue(key, out var value)) element.SetValue(property, value);
        }
    }

    private static Button Button(string text, Func<Task> click)
    {
        var button = new Button { Content = text };
        button.Click += async (_, _) => await click();
        return button;
    }

    private static void Accent(Button button) => Theme(button, FrameworkElement.StyleProperty, "AccentButtonStyle");

    private static void Put(Grid parent, FrameworkElement child, int row = 0, int column = 0)
    {
        Grid.SetRow(child, row);
        Grid.SetColumn(child, column);
        parent.Children.Add(child);
    }
}
