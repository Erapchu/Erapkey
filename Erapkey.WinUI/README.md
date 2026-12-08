# Erapkey · WinUI 3 client

A port of the WPF client (Erapkey.Desktop) to WinUI 3, with the same features in one window. Unlocking, or creating a vault on first run, happens in that window: there is no separate login window. The other WPF windows (messages, the SSH agent confirmation, browser pairing, change password) are `ContentDialog`s in the main window, which comes forward from the tray when one is needed.

Both clients work on the same data and share their logic through Erapkey.Core (cross-platform) and Erapkey.Windows (Win32 and WinRT, no UI framework). The view models are per client: the WinUI ones are ports of the WPF ones.

The WPF client is still the one that ships. Releases, the Velopack package (`Erapkey.App`) and the installer are built from Erapkey.Desktop.

## Run

On Windows x64 with the .NET 11 SDK:

```powershell
dotnet build .\Erapkey.WinUI\Erapkey.WinUI.csproj
& (Get-ChildItem .\Erapkey.WinUI\bin\Debug -Filter Erapkey.exe -Recurse | Select-Object -First 1 -ExpandProperty FullName)
```

The executable is `Erapkey.exe`, like the WPF one. They share the single-instance lock, so only one of them runs at a time: starting a second copy brings the running one forward.

- A Debug build uses the Dev data folder, `%LocalAppData%\Erapkey.Dev`, the same one a WPF Debug build uses. A Release build uses the real one, `%LocalAppData%\Erapkey`.
- To try it on a throwaway vault, set `ERAPKEY_DATA_DIR` to an empty folder before starting it. It opens on the "create a vault" screen.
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
  - drag entries onto a group, or onto "All" to take them out of their group.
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
| Details card and ModalHost editor | A card with a `DataTemplateSelector` per entry type, edited in place |
| Settings sections | `SettingsCard` / `SettingsExpander` |
| Message, SSH and pairing windows; modal dialogs | `ContentDialog`s, one at a time (`Services/DialogService.cs`) |
| Toasts | `InfoBar` |
| Converters and triggers | `x:Bind` function bindings (`Helpers/Ui.cs`) |
| Hidden interprocess window and tray icon | `MessageWindow` and `NotifyIcon` from Erapkey.Windows |

## Differences from the WPF client

- The file pickers (SSH key import and save) start in Documents: WinUI pickers cannot start in `~/.ssh`.
- Cards show the network as a text badge, not the drawn logos.
- Groups have a context menu instead of the "…" button that shows on hover, and an "Add group" row instead of the "+" in the header.
- Theme and language are saved when they change, not when the window closes.

## CI

`.github/workflows/winui-preview.yml` publishes a self-contained build on pushes to `experiment/winui3-mica` and uploads it with screenshots of the first-run screen in light and dark. Screenshots of the unlocked window would need a seeded test vault.
