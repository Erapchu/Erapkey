using CoreGraphics;
using Erapkey.Core.Models;
using Erapkey.Core.Services;
using Foundation;
using UniformTypeIdentifiers;
using UIKit;

namespace Erapkey.iOS;

internal sealed class VaultUi
{
    private static readonly UIColor Accent = UIColor.FromRGB(0x35, 0x6e, 0xf6);
    private readonly UIWindow _window;
    private readonly UINavigationController _nav;
    private readonly VaultSession _vault;
    private readonly SemaphoreSlim _operations = new(1, 1);
    private ImportPickerDelegate? _pickerDelegate;
    private int _screen;
    private bool _unlocked;

    internal VaultUi(UIWindow window)
    {
        _window = window;
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Erapkey");
#if DEBUG
        var capture = Environment.GetCommandLineArgs().FirstOrDefault(a => a is "--preview-unlock" or "--preview-list" or "--preview-detail");
        if (capture is not null)
            folder = Path.Combine(Path.GetTempPath(), "erapkey-ios-" + Guid.NewGuid().ToString("N"));
#endif
        _vault = new VaultSession(folder);
        _nav = new UINavigationController { NavigationBar = { PrefersLargeTitles = true } };
        window.TintColor = Accent;
        window.RootViewController = _nav;
        ShowUnlock();
#if DEBUG
        if (capture is not null) _ = ShowDemoAsync(capture);
#endif
    }

    private void ShowUnlock()
    {
        var controller = new PanelController("Erapkey");
        controller.Append(Hero("lock.shield", "Your vault", "Passwords and more, stored on this device."));

        UITextField? password = null;
        UIButton? open = null;
        var status = Text("", UIFontTextStyle.Footnote, UIColor.SecondaryLabel);
        if (_vault.HasFile)
        {
            password = new UITextField
            {
                Placeholder = "Master password",
                SecureTextEntry = true,
                BorderStyle = UITextBorderStyle.RoundedRect,
                TextContentType = UITextContentType.Password,
                AutocapitalizationType = UITextAutocapitalizationType.None,
                AutocorrectionType = UITextAutocorrectionType.No,
                ReturnKeyType = UIReturnKeyType.Go,
                AccessibilityIdentifier = "master-password",
            };
            var field = password;
            controller.Append(field);
            async void Open(object? sender, EventArgs e)
            {
                if (open is null || !open.Enabled) return;
                var text = field.Text ?? "";
                field.Text = "";
                field.ResignFirstResponder();
                if (text.Length == 0) { status.Text = "Enter the master password."; return; }
                open.Enabled = false;
                status.Text = "Unlocking…";
                int screen = _screen;
                try
                {
                    await _operations.WaitAsync();
                    try
                    {
                        if (screen != _screen) return;
                        var result = await _vault.UnlockAsync(text);
                        if (screen != _screen) { await _vault.LockAsync(); return; }
                        if (result == CredentialLoadResult.Loaded) ShowList();
                        else status.Text = result == CredentialLoadResult.NewerVersion
                            ? "This vault was created by a newer Erapkey."
                            : "Could not open this vault. Check the master password and file.";
                    }
                    finally { _operations.Release(); }
                }
                finally { open.Enabled = true; }
            }
            open = Button("Unlock", Open, primary: true);
            controller.Append(open);
            field.ShouldReturn = _ => { Open(null, EventArgs.Empty); return true; };
        }
        else
        {
            controller.Append(Text("Import an encrypted .dat from Erapkey for Windows. The original stays untouched.",
                UIFontTextStyle.Body, UIColor.SecondaryLabel));
            controller.Append(Button("Choose vault file", (_, _) => PickFile(controller, status), primary: true));
        }
        controller.Append(status);
        _nav.SetViewControllers([controller], false);
    }

    private void PickFile(UIViewController presenter, UILabel status)
    {
        var picker = new UIDocumentPickerViewController([UTTypes.Data], asCopy: true);
        _pickerDelegate = new ImportPickerDelegate(url =>
        {
            bool access = url.StartAccessingSecurityScopedResource();
            try
            {
                _vault.ImportCopy(url.Path ?? throw new IOException("Missing file path."));
                ShowUnlock();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                status.Text = "Could not import that file.";
            }
            finally
            {
                if (access) url.StopAccessingSecurityScopedResource();
            }
        });
        picker.Delegate = _pickerDelegate;
        presenter.PresentViewController(picker, true, null);
    }

    private void ShowList()
    {
        _unlocked = true;
        var list = new EntriesController(_vault.List(), ShowDetail);
        list.NavigationItem.LeftBarButtonItem = new UIBarButtonItem("Lock", UIBarButtonItemStyle.Plain, (_, _) => Lock());
        list.NavigationItem.RightBarButtonItem = new UIBarButtonItem(UIBarButtonSystemItem.Action, (_, _) =>
        {
            if (!_unlocked) return;
            var sheet = new UIActivityViewController([NSUrl.FromFilename(_vault.FilePath)], null);
            if (sheet.PopoverPresentationController is { } popover)
                popover.SourceItem = list.NavigationItem.RightBarButtonItem;
            list.PresentViewController(sheet, true, null);
        });
        _nav.SetViewControllers([list], false);
    }

    private void ShowDetail(Guid id, bool animated = true)
    {
        if (!_unlocked || _vault.Get(id) is not { } entry) return;
        var detail = new PanelController("Item");
        detail.NavigationItem.LargeTitleDisplayMode = UINavigationItemLargeTitleDisplayMode.Never;
        detail.Append(Hero(Symbol(entry.Type), entry.NameField.Value ?? "Untitled item", TypeLabel(entry.Type)));

        if (entry.Login is { } login)
        {
            detail.Append(Field("Username", login.LoginField.Value ?? ""));
            detail.Append(Field("Website", login.SiteField.Value ?? ""));
            var secret = Text("••••••••", UIFontTextStyle.Body);
            detail.Append(Field("Password", secret));
            detail.Append(Button("Show / hide password", (_, _) =>
            {
                if (!_unlocked) return;
                secret.Text = secret.Text == "••••••••" ? _vault.Get(id)?.Login?.PasswordField.Value ?? "" : "••••••••";
            }));
            detail.OnDisappearing = () => secret.Text = "••••••••";
        }
        else
        {
            detail.Append(Text("This entry is kept in the vault. Its fields aren't shown in this preview.",
                UIFontTextStyle.Body, UIColor.SecondaryLabel));
        }
        var title = entry.NameField.Value ?? "";
        detail.NavigationItem.RightBarButtonItem = new UIBarButtonItem(UIBarButtonSystemItem.Edit, (_, _) => EditTitle(detail, id, title));
        _nav.PushViewController(detail, animated);
    }

    private void EditTitle(UIViewController detail, Guid id, string title)
    {
        var editor = UIAlertController.Create("Rename item", null, UIAlertControllerStyle.Alert);
        editor.AddTextField(field => { field.Text = title; field.Placeholder = "Name"; });
        editor.AddAction(UIAlertAction.Create("Cancel", UIAlertActionStyle.Cancel, null));
        editor.AddAction(UIAlertAction.Create("Save", UIAlertActionStyle.Default, async _ =>
        {
            var name = editor.TextFields?[0].Text?.Trim();
            if (string.IsNullOrEmpty(name) || name == title) return;
            int screen = _screen;
            await _operations.WaitAsync();
            try
            {
                if (screen != _screen || !_unlocked) return;
                await _vault.RenameAsync(id, name);
                if (screen == _screen) { ShowList(); ShowDetail(id, animated: false); }
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                if (screen == _screen)
                {
                    var failure = UIAlertController.Create("Could not save", "The item was not renamed.", UIAlertControllerStyle.Alert);
                    failure.AddAction(UIAlertAction.Create("OK", UIAlertActionStyle.Default, null));
                    detail.PresentViewController(failure, true, null);
                }
            }
            finally { _operations.Release(); }
        }));
        detail.PresentViewController(editor, true, null);
    }

    internal async void Lock()
    {
        _screen++;
        _unlocked = false;
        _nav.View?.EndEditing(true);
        _nav.DismissViewController(false, null);
        ShowUnlock();
        await _operations.WaitAsync();
        try { await _vault.LockAsync(); }
        finally { _operations.Release(); }
    }

#if DEBUG
    private async Task ShowDemoAsync(string capture)
    {
        try
        {
            var id = await _vault.RunDemoAsync();
            if (capture == "--preview-unlock") { await _vault.LockAsync(); ShowUnlock(); }
            else
            {
                ShowList();
                if (capture == "--preview-detail") ShowDetail(id, animated: false);
            }
            var marker = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "erapkey-preview-ready");
            File.WriteAllText(marker, capture);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Erapkey simulator demo: " + ex);
        }
    }
#endif

    internal static string TypeLabel(CredentialType type) => type switch
    {
        CredentialType.Login => "Login",
        CredentialType.Card => "Payment card",
        CredentialType.SshKey => "SSH key",
        CredentialType.Host => "Host",
        _ => "Item",
    };

    internal static string Symbol(CredentialType type) => type switch
    {
        CredentialType.Login => "key.fill",
        CredentialType.Card => "creditcard.fill",
        CredentialType.SshKey => "terminal.fill",
        CredentialType.Host => "server.rack",
        _ => "lock.fill",
    };

    private static UILabel Text(string value, UIFontTextStyle style, UIColor? color = null) => new()
    {
        Text = value, Font = UIFont.GetPreferredFontForTextStyle(style) ?? UIFont.SystemFontOfSize(17), TextColor = color ?? UIColor.Label,
        Lines = 0, AdjustsFontForContentSizeCategory = true,
    };

    private static UIView Hero(string symbol, string title, string subtitle)
    {
        var icon = new UIImageView(UIImage.GetSystemImage(symbol) ?? new UIImage())
        {
            TintColor = Accent, ContentMode = UIViewContentMode.ScaleAspectFit,
        };
        icon.HeightAnchor.ConstraintEqualTo(44).Active = true;
        icon.WidthAnchor.ConstraintEqualTo(44).Active = true;
        var result = new UIStackView([icon, Text(title, UIFontTextStyle.Title1), Text(subtitle, UIFontTextStyle.Subheadline, UIColor.SecondaryLabel)])
        { Axis = UILayoutConstraintAxis.Vertical, Alignment = UIStackViewAlignment.Leading, Spacing = 8 };
        return result;
    }

    private static UIView Field(string name, string value) =>
        Field(name, Text(string.IsNullOrEmpty(value) ? "Not set" : value, UIFontTextStyle.Body));

    private static UIView Field(string name, UILabel value) =>
        new UIStackView([Text(name, UIFontTextStyle.Caption1, UIColor.SecondaryLabel), value])
        {
            Axis = UILayoutConstraintAxis.Vertical, Spacing = 5, BackgroundColor = UIColor.SecondarySystemGroupedBackground,
            LayoutMarginsRelativeArrangement = true, LayoutMargins = new UIEdgeInsets(14, 16, 14, 16),
            Layer = { CornerRadius = 14 },
        };

    private static UIButton Button(string title, EventHandler handler, bool primary = false)
    {
        var button = UIButton.FromType(UIButtonType.System);
        button.SetTitle(title, UIControlState.Normal);
        button.HeightAnchor.ConstraintGreaterThanOrEqualTo(48).Active = true;
        if (primary)
        {
            button.BackgroundColor = Accent;
            button.SetTitleColor(UIColor.White, UIControlState.Normal);
            button.Layer.CornerRadius = 14;
        }
        button.TouchUpInside += handler;
        return button;
    }

    private sealed class ImportPickerDelegate(Action<NSUrl> picked) : UIDocumentPickerDelegate
    {
        public override void DidPickDocument(UIDocumentPickerViewController controller, NSUrl[] urls)
        {
            if (urls.Length > 0) picked(urls[0]);
        }
    }
}

internal sealed class PanelController : UIViewController
{
    private readonly UIStackView _stack = new() { Axis = UILayoutConstraintAxis.Vertical, Spacing = 16, TranslatesAutoresizingMaskIntoConstraints = false };
    internal Action? OnDisappearing { get; set; }

    internal PanelController(string title) => Title = title;
    internal void Append(UIView view) => _stack.AddArrangedSubview(view);

    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        var view = View!;
        view.BackgroundColor = UIColor.SystemGroupedBackground;
        var scroll = new UIScrollView { TranslatesAutoresizingMaskIntoConstraints = false, KeyboardDismissMode = UIScrollViewKeyboardDismissMode.Interactive };
        view.AddSubview(scroll);
        scroll.AddSubview(_stack);
        NSLayoutConstraint.ActivateConstraints([
            scroll.TopAnchor.ConstraintEqualTo(view.SafeAreaLayoutGuide.TopAnchor),
            scroll.LeadingAnchor.ConstraintEqualTo(view.LeadingAnchor),
            scroll.TrailingAnchor.ConstraintEqualTo(view.TrailingAnchor),
            scroll.BottomAnchor.ConstraintEqualTo(view.KeyboardLayoutGuide.TopAnchor),
            _stack.TopAnchor.ConstraintEqualTo(scroll.ContentLayoutGuide.TopAnchor, 24),
            _stack.BottomAnchor.ConstraintEqualTo(scroll.ContentLayoutGuide.BottomAnchor, -24),
            _stack.CenterXAnchor.ConstraintEqualTo(scroll.FrameLayoutGuide.CenterXAnchor),
            _stack.WidthAnchor.ConstraintEqualTo(scroll.FrameLayoutGuide.WidthAnchor, -40),
            _stack.LeadingAnchor.ConstraintEqualTo(scroll.ContentLayoutGuide.LeadingAnchor, 20),
            _stack.TrailingAnchor.ConstraintEqualTo(scroll.ContentLayoutGuide.TrailingAnchor, -20),
        ]);
    }

    public override void ViewWillDisappear(bool animated)
    {
        OnDisappearing?.Invoke();
        base.ViewWillDisappear(animated);
    }
}

internal sealed class EntriesController(EntrySummary[] entries, Action<Guid, bool> selected) : UITableViewController(UITableViewStyle.InsetGrouped)
{
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        Title = "Vault";
        NavigationItem.LargeTitleDisplayMode = UINavigationItemLargeTitleDisplayMode.Always;
        TableView!.RowHeight = UITableView.AutomaticDimension;
        TableView.EstimatedRowHeight = 62;
    }

    public override nint RowsInSection(UITableView tableView, nint section) => entries.Length;
    public override string TitleForHeader(UITableView tableView, nint section) => $"All items · {entries.Length}";

    public override UITableViewCell GetCell(UITableView tableView, NSIndexPath indexPath)
    {
        const string reuse = "entry";
        var cell = tableView.DequeueReusableCell(reuse) ?? new UITableViewCell(UITableViewCellStyle.Default, reuse);
        var entry = entries[indexPath.Row];
        var content = UIListContentConfiguration.SubtitleCellConfiguration;
        content.Text = entry.Title;
        content.SecondaryText = string.IsNullOrEmpty(entry.Subtitle) ? VaultUi.TypeLabel(entry.Type) : entry.Subtitle;
        content.Image = UIImage.GetSystemImage(VaultUi.Symbol(entry.Type));
        cell.ContentConfiguration = content;
        cell.Accessory = UITableViewCellAccessory.DisclosureIndicator;
        return cell;
    }

    public override void RowSelected(UITableView tableView, NSIndexPath indexPath)
    {
        tableView.DeselectRow(indexPath, true);
        selected(entries[indexPath.Row].Id, true);
    }
}
