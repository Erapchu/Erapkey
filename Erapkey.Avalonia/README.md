# Erapkey Avalonia preview

A first desktop slice of Erapkey on Avalonia SimpleTheme. It uses the existing Erapkey.Core, with no change to the vault format, encryption, or WPF project. The only Core change is granting this preview assembly access to the existing isolated-vault constructor and lock/unlock methods.

**Test data only.** This project uses its own `Erapkey.Avalonia.Preview` subdirectory of the platform's local app-data folder. It never opens the WPF vault. This preview is not a replacement for the existing password manager: cloud sync, Windows Hello, automatic locking, browser integration, mobile targets, other entry editors, and app-level NativeAOT are not included. Configured TOTP codes can be displayed but TOTP setup is not part of this slice.

## Run

From the repository root with the pinned .NET 11 SDK:

```sh
dotnet run --project Erapkey.Avalonia -c Release
```

Create a separate preview vault, add a dummy login, edit it and lock/reopen the vault. On a wide window the navigation, list and card sit side by side. At widths below 790 logical pixels, the list navigates to a separate detail surface. The narrow desktop layout is not a mobile build.

The window requests Mica on Windows 11 via `TransparencyLevelHint`; SimpleTheme is independent of that backdrop. The sidebar leaves it exposed, while the list and details are solid. On a system without Mica, a light/dark palette brush is used instead. Use `ActualTransparencyLevel` in the debugger to inspect what applies. Check the effect on Windows 11 with system transparency enabled; Linux headless screenshots show the fallback, not Mica or native Windows chrome.

## Headless integration smoke

```sh
dotnet run --project Erapkey.Avalonia -c Release -p:HeadlessSmoke=true -- --smoke
```

This uses a temporary directory, creates an encrypted synthetic vault, tests password confirmation, adding and editing a login, searching, TOTP display, narrow navigation and reopening from disk with a fresh Core service. It also checks that a wrong password does not expose the workspace. Add an output directory after `--smoke` to capture UI screenshots with dummy data. Do not use the HeadlessSmoke build for normal interactive runs.
