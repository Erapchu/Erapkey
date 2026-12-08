# Erapkey · WinUI 3 mockup

A Windows-only mockup of the Erapkey.Desktop main window. It keeps the WPF layout: sidebar with categories and groups, entries list, details card, settings pages and trash. It is built only from stock WinUI 3 and Windows Community Toolkit controls with the default Fluent theme and Mica. All data is demo data held in memory: nothing is read from or written to disk, and no vault is opened.

## Run

On Windows x64 with the .NET 11 SDK:

```powershell
dotnet build .\Erapkey.WinUI\Erapkey.WinUI.csproj
$exe = Get-ChildItem .\Erapkey.WinUI\bin\Debug -Filter Erapkey.WinUI.exe -Recurse |
    Select-Object -First 1 -ExpandProperty FullName
& $exe --dark --select=GitHub
```

Startup flags (all optional; they only pick what the window shows first):

| Flag | Effect |
| --- | --- |
| `--light`, `--dark` | Theme; without either the Windows theme is used |
| `--page=trash\|settings\|appearance\|security\|sync\|about` | Open a page other than the entries |
| `--category=logins\|sshkeys\|cards\|hosts` | Filter the list by a category |
| `--select=<name>` | Select an entry by name |
| `--edit`, `--new` | Edit the selected entry, or start a new login |
| `--dialog=group` | Open the "Add group" dialog |

Windows 11 with transparency enabled is needed to see actual Mica.

## How it maps to the WPF client

| WPF | WinUI |
| --- | --- |
| Custom sidebar | `NavigationView` (left, fixed) with headers, group context menu and an "Add group" row |
| Page title | `BreadcrumbBar` (Settings › subpage) |
| Entries list with letter/month headers | Grouped `ListView` over `CollectionViewSource` |
| Sort popup | `DropDownButton` + `RadioMenuFlyoutItem` |
| Details card and editors | Card `Border` with `DataTemplateSelector` per entry type |
| Settings sections | `SettingsCard` / `SettingsExpander` |
| Password strength bar | `ProgressBar` (error/paused states) |
| Toasts | `InfoBar` |
| Dialogs | `ContentDialog` |
| Converters and triggers | `x:Bind` function bindings (`Helpers/Ui.cs`) |

Strings come from Erapkey.Language through Core's `LocalizationManager`; changing the language opens the window again.

## Not included

Login/unlock window, tray, other windows, real vault and services (sync, SSH agent, browser extension, updates, backups only show demo state), drag-and-drop of entries onto groups, favicons and card brand logos, the hover "…" button on groups (replaced by the context menu) and the "+" in the groups header (replaced by the "Add group" row).
