# Erapkey · WinUI 3 preview

A Windows-only comparison with the WPF and Avalonia clients. Uses WinUI's stock Fluent controls (including NavigationView, ListView, PasswordBox and ContentDialog) and Windows' `MicaBackdrop` on the window. Windows uses a solid fallback when Mica is unavailable. The right pane uses an entrance theme transition; the edit dialog uses WinUI's own animation.

## Run

On Windows x64, with the .NET 11 SDK, Visual Studio's WinUI workload and the Windows SDK installed, open a Developer PowerShell in the repository:

```powershell
msbuild .\Erapkey.WinUI\Erapkey.WinUI.csproj /restore /p:Configuration=Release
$exe = Get-ChildItem .\Erapkey.WinUI\bin\Release -Filter Erapkey.WinUI.exe -Recurse |
    Select-Object -First 1 -ExpandProperty FullName
& $exe --preview --light
& $exe --preview --dark
& $exe --preview --dark --unlock
& $exe --preview --light --editor
```

`--preview` is a no-disk demo with five synthetic logins. Without it, create or unlock a new encrypted test vault using the real Erapkey Core. Its path is `%LOCALAPPDATA%\Erapkey.WinUI.Preview\erapkey.dat`, separate from WPF and Avalonia. Use only dummy data. Do not copy your real vault here.

Windows 11 with transparency enabled is needed to evaluate actual Mica. Light/dark are selected with CLI switches or inherited from Windows when neither is supplied.

### Included

Create/open and lock a test vault, filter and search entries, view metadata and masked login passwords, show existing TOTP codes, and add or edit a login. Narrow windows show a list or a record at a time. No importer, passkeys/Hello, browser integration, sync, system auto-lock or full WPF parity. No NativeAOT claim.
