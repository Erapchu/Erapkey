using Erapkey.Core.Services;
using Erapkey.Core.Services.Browser;
using Erapkey.WinUI.Helpers;
using Erapkey.WinUI.Views.Dialogs;

namespace Erapkey.WinUI.Services;

/// <summary>The WinUI side of <see cref="IVaultHost"/>: the vault of <see cref="App"/> and dialogs in its window.</summary>
internal sealed class WinUIVaultHost(App app) : IVaultHost
{
    public Task<CredentialsCryptoService> GetUnlockedVaultAsync(CancellationToken cancellationToken) =>
        app.Dispatcher.InvokeAsync(() => app.UnlockedVault!, cancellationToken);

    public void RequestUnlock() => app.Dispatcher.TryEnqueue(app.ShowVault);

    public Task ShowEntryAsync(Guid entryId, CancellationToken cancellationToken) =>
        app.Dispatcher.InvokeAsync(() => app.ShowEntry(entryId), cancellationToken);

    public Task<bool> ConfirmBrowserPairingAsync(BrowserPairingRequest request, CancellationToken cancellationToken) =>
        app.Dispatcher.InvokeTaskAsync(() => PromptDialogs.ConfirmBrowserPairingAsync(app.Window.Dialogs, request, cancellationToken),
            cancellationToken);

    public Task<(bool Allowed, bool Remember)> ConfirmSshRequestAsync(string keyName, PipeClient client, CancellationToken cancellationToken) =>
        app.Dispatcher.InvokeTaskAsync(() => PromptDialogs.ConfirmSshRequestAsync(app.Window.Dialogs, keyName, client, cancellationToken),
            cancellationToken);
}
