using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Erapkey.Core.Services;
using Erapkey.Windows.WindowsHello;
using Erapkey.WinUI.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Security.Cryptography;

namespace Erapkey.WinUI.ViewModels;

/// <summary>
/// The unlock screen, ported from the WPF LoginWindowViewModel: creates the vault on the first start, otherwise opens it
/// with the master password or with Windows Hello.
/// </summary>
public sealed partial class UnlockViewModel : ObservableObject
{
    private readonly Func<Task<IServiceProvider>> _prepareServices;
    private CancellationTokenSource? _cancellation;
    private bool _windowsHelloAsked;

    /// <summary>The vault is open; the services of this unlock are ready.</summary>
    public event Action? Accepted;

    /// <param name="windowsHelloOffered">
    /// Offer Windows Hello: it is turned on and windowsHello.dat holds the vault key from a master password typed less than
    /// 14 days ago (<see cref="WindowsHelloUnlock.IsOffered"/>).
    /// </param>
    public UnlockViewModel(Func<Task<IServiceProvider>> prepareServices, bool vaultExists, bool windowsHelloOffered)
    {
        _prepareServices = prepareServices;
        IsCreatingVault = !vaultExists;
        WindowsHelloOffered = vaultExists && windowsHelloOffered;
        HintText = IsCreatingVault ? L.Get("NewPassword") : L.Get("Password");
    }

    public bool IsCreatingVault { get; }

    public string HintText { get; }

    [ObservableProperty]
    public partial bool Loading { get; set; }

    [ObservableProperty]
    public partial string HelperText { get; set; } = "";

    /// <summary>Whether the vault can be unlocked with Windows Hello instead of the master password.</summary>
    [ObservableProperty]
    public partial bool WindowsHelloOffered { get; set; }

    [ObservableProperty]
    public partial bool IsCapsLockEnabled { get; set; }

    /// <summary>Set by the view from its PasswordBox; not observable, so it is not copied into bindings.</summary>
    public string Password { get; set; } = "";

    /// <summary>The window over which Windows shows the Windows Hello prompt.</summary>
    public IntPtr OwnerHandle { get; set; }

    public void RefreshCapsLock() => IsCapsLockEnabled = Console.CapsLock;

    /// <summary>Offers Windows Hello once, when the screen is first shown; cancelling its prompt leaves the password field ready.</summary>
    public void OfferWindowsHelloOnce()
    {
        if (_windowsHelloAsked || !WindowsHelloOffered)
            return;

        _windowsHelloAsked = true;
        UnlockWithWindowsHelloCommand.Execute(null);
    }

    /// <summary>Stops an unlock in progress, e.g. when Windows locks.</summary>
    public void Cancel() => _cancellation?.Cancel();

    [RelayCommand]
    private async Task UnlockAsync()
    {
        var password = Password;
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
        {
            HelperText = L.Get("Minimum8Characters");
            return;
        }

        HelperText = "";
        await OpenVaultAsync(service => service.LoadCredentialsAsync(password, IsCreatingVault), typed: true);
    }

    [RelayCommand]
    private async Task UnlockWithWindowsHelloAsync()
    {
        if (Loading)
            return;

        HelperText = "";
        ILogger<UnlockViewModel>? logger = null;
        try
        {
            Loading = true;
            var cancellationToken = RestartCancellation();
            var services = await _prepareServices();
            cancellationToken.ThrowIfCancellationRequested();
            logger = services.GetRequiredService<ILogger<UnlockViewModel>>();

            var (outcome, vaultKey) = await services.GetRequiredService<WindowsHelloUnlock>().UnlockAsync(OwnerHandle);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (outcome == WindowsHelloOutcome.Unlocked)
                {
                    Loading = false;
                    await OpenVaultAsync(service => service.LoadCredentialsAsync(vaultKey), typed: false);
                    return;
                }
            }
            finally
            {
                if (vaultKey is not null)
                    CryptographicOperations.ZeroMemory(vaultKey);
            }

            switch (outcome)
            {
                case WindowsHelloOutcome.KeyLost:
                    WindowsHelloOffered = false;
                    HelperText = L.Get("WindowsHelloKeyLost");
                    break;
                case WindowsHelloOutcome.Failed:
                    HelperText = L.Get("WindowsHelloFailed");
                    break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            // Startup failures are reported by App.
            logger?.LogError(ex, string.Empty);
        }
        finally
        {
            Loading = false;
        }
    }

    /// <summary>
    /// Opens the vault with <paramref name="load"/>: with the typed master password, or with the vault key from
    /// Windows Hello (<paramref name="typed"/> false).
    /// </summary>
    private async Task OpenVaultAsync(Func<CredentialsCryptoService, Task<CredentialLoadResult>> load, bool typed)
    {
        ILogger<UnlockViewModel>? logger = null;
        try
        {
            Loading = true;
            var cancellationToken = RestartCancellation();

            var services = await _prepareServices();
            cancellationToken.ThrowIfCancellationRequested();
            logger = services.GetRequiredService<ILogger<UnlockViewModel>>();
            var vault = services.GetRequiredService<CredentialsCryptoService>();
            var result = await load(vault);
            if (cancellationToken.IsCancellationRequested)
                await vault.ClearAsync();
            cancellationToken.ThrowIfCancellationRequested();

            switch (result)
            {
                case CredentialLoadResult.Loaded:
                    Password = "";
                    Accepted?.Invoke();
                    return;
                case CredentialLoadResult.NewerVersion:
                    HelperText = L.Get("VaultNewerVersion");
                    break;
                case CredentialLoadResult.WrongKey:
                    // The stored vault key no longer opens the vault: offer only the master password from now on.
                    services.GetRequiredService<WindowsHelloUnlock>().ForgetStoredKey();
                    WindowsHelloOffered = false;
                    HelperText = L.Get("WindowsHelloPasswordOutdated");
                    break;
                default:
                    HelperText = typed ? L.Get("PasswordIsIncorrect") : L.Get("WindowsHelloFailed");
                    break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            logger?.LogError(ex, string.Empty);
        }
        finally
        {
            Loading = false;
        }
    }

    private CancellationToken RestartCancellation()
    {
        _cancellation?.Cancel();
        _cancellation = new CancellationTokenSource();
        return _cancellation.Token;
    }
}
