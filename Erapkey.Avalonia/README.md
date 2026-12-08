# Erapkey Avalonia preview

A first desktop slice of Erapkey on Avalonia SimpleTheme. It uses the existing Erapkey.Core, with no change to the vault format, encryption, or WPF project. The only Core change is granting this preview assembly access to the existing isolated-vault constructor and lock/unlock methods.

**Test data only.** This project uses its own `Erapkey.Avalonia.Preview` subdirectory of the platform's local app-data folder. It never opens the WPF vault. This preview is not a replacement for the existing password manager: cloud sync, Windows Hello, automatic locking, browser integration, mobile targets, other entry editors, and app-level NativeAOT are not included. Configured TOTP codes can be displayed but TOTP setup is not part of this slice.

## Run

From the repository root with the pinned .NET 11 SDK:

```sh
dotnet run --project Erapkey.Avalonia -c Release
```

Create a separate preview vault, add a dummy login, edit it and lock/reopen the vault.

The main window follows the WPF `MainWindow` layout: a 200 px sidebar (all entries, categories, password groups), then search and **New item** above the list, a splitter, and the details card with copy buttons. Controls use stock SimpleTheme with no palette of its own; only its `Theme*Brush` resources are referenced, so light and dark follow the system. Labels come from the shared `Erapkey.Language` resources through Core's `LocalizationManager`. Icons are plain outline geometry (`Controls.cs`), so they render on any platform.

The window asks for Mica (`TransparencyLevelHint="Mica, None"`). With Mica the window background is transparent and the backdrop shows around the cards; otherwise (Windows 10, transparency off, other platforms) the theme background is drawn. Check the effect on Windows 11 with system transparency enabled; headless screenshots show the fallback.

## Headless integration smoke

```sh
dotnet run --project Erapkey.Avalonia -c Release -p:HeadlessSmoke=true -- --smoke
```

This uses a temporary directory, creates an encrypted synthetic vault, tests password confirmation, adding and editing a login, category filtering, searching, TOTP display and reopening from disk with a fresh Core service. It also checks that a wrong password does not expose the workspace. Add an output directory after `--smoke` to capture UI screenshots with dummy data. Do not use the HeadlessSmoke build for normal interactive runs.
