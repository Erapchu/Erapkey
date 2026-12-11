# Erapkey · WinUI 3 client

A port of the WPF client (Erapkey.Desktop) to WinUI 3, with the same features in one window. Unlocking, or creating a vault on first run, happens in that window: there is no separate login window. The other WPF windows (messages, the SSH agent confirmation, browser pairing, change password) are `ContentDialog`s in the main window, which comes forward from the tray when one is needed.

Both clients work on the same data and share their logic through Erapkey.Core (cross-platform) and Erapkey.Windows (Win32 and WinRT, no UI framework). The view models are per client: the WinUI ones are ports of the WPF ones.

The WPF client is still the one that ships by default. The release workflow can build either client (see [Release](#release)).

## Run

On Windows x64 with the .NET 11 SDK:

```powershell
dotnet build .\Erapkey.WinUI\Erapkey.WinUI.csproj
& (Get-ChildItem .\Erapkey.WinUI\bin\Debug -Filter Erapkey.exe -Recurse | Select-Object -First 1 -ExpandProperty FullName)
```

The executable is `Erapkey.exe`, like the WPF one. They share the single-instance lock, so only one of them runs at a time: starting a second copy brings the running one forward.

- A Debug build uses the Dev data folder, `%LocalAppData%\Erapkey.Dev`, the same one a WPF Debug build uses. A Release build uses the real one, `%LocalAppData%\Erapkey`.
- To try a Debug build on a throwaway vault, set `ERAPKEY_DATA_DIR` to an empty folder before starting it. Release builds ignore this variable. It opens on the "create a vault" screen.
- Windows 11 with transparency turned on is needed to see Mica.

## What it covers

- **Unlock:**
  - create a vault (minimum 8 characters, strength meter) or unlock it;
  - Caps Lock warning;
  - Windows Hello, offered once when the window shows.
- **Window:**
  - size and position are saved;
  - closing hides it to the tray after the first unlock;
  - the tray menu has Exit;
  - one instance only.
- **Locking:** the vault locks after the idle timeout or when Windows locks.
- **Entries (logins, SSH keys, cards, hosts):**
  - search and sort, with letter or month headers;
  - an inline editor with a per-type form.
- **Login fields:**
  - password history;
  - strength meter;
  - TOTP codes with a countdown, set up by pasting a QR image;
  - site favicons.
- **Card fields:**
  - the number is formatted while you type;
  - payment network picker;
  - checksum and expiry warnings.
- **Host fields:**
  - port validation;
  - a linked SSH key;
  - connect, or copy the SSH command.
- **SSH key fields:**
  - import a key from a file, or generate an Ed25519 key;
  - save the private key to a file;
  - fingerprint.
- **Groups:**
  - add, rename, change the icon, delete;
  - "Move to group" in a row's context menu; "No group" takes the entry out of its group.
- **Trash:** restore, delete for good, empty; entries are purged after the retention period.
- **Settings:**
  - Appearance: theme, animations.
  - Language: changing it rebuilds the window on the same unlocked vault.
  - Security: change the master password, idle lock, lock with Windows, Windows Hello, SSH agent, browser extension and paired browsers, backups and restore.
  - Cloud sync: Google Drive and Yandex Disk.
  - About: version, updates.
- **Clipboard:** copies are kept out of the clipboard history and cleared after 30 seconds.

## How it maps to the WPF client

| WPF | WinUI |
| --- | --- |
| LoginWindow | `UnlockView` inside `MainWindow` |
| Sidebar | `NavigationView` with headers, a context menu on groups and an "Add group" row |
| Page title | `BreadcrumbBar` (Settings › subpage) |
| Entries list with letter/month headers | Grouped `ListView` over `CollectionViewSource` |
| Sort popup | `DropDownButton` + `RadioMenuFlyoutItem` |
| Details card | A card with a `DataTemplateSelector` per entry type |
| ModalHost editor | `EntryEditorDialog`, a `ContentDialog` with a close button, for adding and editing |
| Delete confirmation | A `Flyout` at the delete button or the list row |
| Settings sections | `SettingsCard` / `SettingsExpander` |
| Message, SSH and pairing windows; modal dialogs | `ContentDialog`s, one at a time (`Services/DialogService.cs`) |
| Toasts | `InfoBar` |
| Converters and triggers | `x:Bind` function bindings (`Helpers/Ui.cs`) |
| Hidden interprocess window and tray icon | `MessageWindow` and `NotifyIcon` from Erapkey.Windows |

## Differences from the WPF client

- The file pickers (SSH key import and save) start in Documents: WinUI pickers cannot start in `~/.ssh`.
- Groups have a context menu instead of the "…" button that shows on hover, and an "Add group" row instead of the "+" in the header.
- Theme and language are saved when they change, not when the window closes.

## Release

`.github/workflows/dotnet-desktop.yml` ("Build and create release", run by hand on master) has a `client` input: `WPF` (default) or `WinUI`.

- Either client is published as a self-contained win-x64 build. WPF is a single ReadyToRun file (WPF does not support Native AOT). WinUI is compiled with Native AOT in Release (`PublishAot` in the csproj) and ships as a folder, as the Windows App SDK can't be bundled into one file.
- Native AOT needs the C++ build tools (MSVC linker) on the build machine: `windows-latest` has them; locally, the "Desktop development with C++" workload.
- Measured on one machine, warm start to the password box: WinUI AOT about 0.23 s, WinUI ReadyToRun 0.42 s, WPF 0.58 s. After unlock, AOT uses about 20 MB less private memory than ReadyToRun.
- The project references only the Windows App SDK parts it uses (WinUI, DWrite, Runtime), not the `Microsoft.WindowsAppSDK` metapackage, which adds Windows AI, Windows ML, semantic search and widgets. That keeps the AOT publish at about 95 MB without symbols (WPF: 165 MB). `vpk pack` leaves the `.pdb` files out of the release by default.
- Both are released under the same version and Velopack package (`Erapkey.App`, `Erapkey.exe`). Releasing WinUI therefore updates installed copies to the WinUI client, and a later WPF release switches them back.
