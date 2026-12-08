using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Erapkey.WinUI.Helpers;
using System.Collections.ObjectModel;
using System.Reflection;

namespace Erapkey.WinUI.ViewModels;

public enum AppTheme { Inherit, Light, Dark }

public sealed record PairedBrowser(string Title, string LastUsed);

public sealed record BackupItem(DateTime CreatedAt, string Reason)
{
    public string CreatedText => Ui.Date(CreatedAt);
}

public sealed partial class CloudAccount(string title) : ObservableObject
{
    public string Title { get; } = title;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedIn), nameof(IsSignedOut), nameof(State))]
    public partial string? UserName { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State))]
    public partial DateTime? LastSync { get; set; }

    public bool IsSignedIn => UserName is not null;
    public bool IsSignedOut => UserName is null;

    public string State => UserName is null
        ? L.Get("SignIn")
        : LastSync is { } sync ? $"{UserName} · {L.Format("LastSyncFormatted", sync.ToLocalTime())}" : UserName;

    [RelayCommand]
    private void SignIn() => UserName = "demo@example.test";

    [RelayCommand]
    private void SignOut()
    {
        UserName = null;
        LastSync = null;
    }

    [RelayCommand]
    private void Sync()
    {
        LastSync = DateTime.UtcNow;
        WeakReferenceMessenger.Default.Send(new StatusRequest(L.Get("SyncSuccess")));
    }
}

/// <summary>Settings and its pages: appearance, security, cloud sync and about. Nothing is stored.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    /// <summary>0: system, 1: English, 2: Russian.</summary>
    [ObservableProperty]
    public partial int LanguageIndex { get; set; }

    [ObservableProperty]
    public partial AppTheme Theme { get; set; }

    public int ThemeIndex
    {
        get => (int)Theme;
        set => Theme = (AppTheme)Math.Max(0, value);
    }

    partial void OnThemeChanged(AppTheme value) => OnPropertyChanged(nameof(ThemeIndex));

    [ObservableProperty]
    public partial bool AnimationsEnabled { get; set; } = true;

    [ObservableProperty]
    public partial int IdleLockIndex { get; set; } = 2;

    [ObservableProperty]
    public partial bool LockOnWindowsLock { get; set; } = true;

    [ObservableProperty]
    public partial bool WindowsHello { get; set; }

    [ObservableProperty]
    public partial bool SshAgent { get; set; } = true;

    public string SshAgentPipePath => @"\\.\pipe\openssh-ssh-agent";

    [ObservableProperty]
    public partial bool BrowserExtension { get; set; } = true;

    public ObservableCollection<PairedBrowser> PairedBrowsers { get; } =
        [new("Microsoft Edge", "08-12-2026, 10:41"), new("Firefox", "02-12-2026, 19:05")];

    public ObservableCollection<BackupItem> Backups { get; } =
    [
        new(DateTime.UtcNow.AddHours(-3), L.Get("BackupReasonDaily")),
        new(DateTime.UtcNow.AddDays(-2), L.Get("BackupReasonSync")),
        new(DateTime.UtcNow.AddDays(-9), L.Get("BackupReasonPassword"))
    ];

    public CloudAccount GoogleDrive { get; } = new("Google Drive") { UserName = "demo@example.test", LastSync = DateTime.UtcNow.AddMinutes(-42) };
    public CloudAccount YandexDisk { get; } = new(L.Get("YandexDisk"));

    [ObservableProperty]
    public partial bool CheckUpdatesAutomatically { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateAvailableText))]
    public partial bool IsUpdateReady { get; set; }

    [ObservableProperty]
    public partial string UpdateStatus { get; set; } = L.Get("UpdateUpToDate");

    public string UpdateAvailableText => L.Format("UpdateAvailableShort", "1.0.1");

    public string AppVersion { get; } =
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "1.0.0";

    [RelayCommand]
    private void RemovePairing(PairedBrowser browser) => PairedBrowsers.Remove(browser);

    [RelayCommand]
    private void RestoreBackup(BackupItem backup) =>
        WeakReferenceMessenger.Default.Send(new StatusRequest(L.Get("BackupNothingToRestore")));

    [RelayCommand]
    private void Demo(string key) =>
        WeakReferenceMessenger.Default.Send(new StatusRequest(L.Get(key)));

    [RelayCommand]
    private void CheckForUpdates()
    {
        UpdateStatus = L.Format("UpdateReadyToInstall", "1.0.1");
        IsUpdateReady = true;
    }
}
