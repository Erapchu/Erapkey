using Erapkey.Core.Services;
using Erapkey.Core.Services.Browser;
using Erapkey.Desktop.Views.Windows;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Erapkey.Desktop.Services
{
    /// <summary>The WPF side of <see cref="IVaultHost"/>: the vault of <see cref="App"/> and its question windows.</summary>
    internal sealed class DesktopVaultHost : IVaultHost
    {
        private static App App => (App)Application.Current;

        public async Task<CredentialsCryptoService> GetUnlockedVaultAsync(CancellationToken cancellationToken) =>
            await App.Dispatcher.InvokeAsync(() => App.UnlockedVault, DispatcherPriority.Normal, cancellationToken);

        public void RequestUnlock() => App.RequestUnlock();

        public async Task ShowEntryAsync(Guid entryId, CancellationToken cancellationToken) =>
            await App.Dispatcher.InvokeAsync(() => App.ShowEntry(entryId), DispatcherPriority.Normal, cancellationToken);

        public Task<bool> ConfirmBrowserPairingAsync(BrowserPairingRequest request, CancellationToken cancellationToken) =>
            App.Dispatcher.InvokeAsync(() =>
            {
                var result = new TaskCompletionSource<bool>();
                var window = new BrowserPairingWindow(request);
                var registration = cancellationToken.Register(() => window.Dispatcher.BeginInvoke(window.Close));
                window.Closed += (_, _) =>
                {
                    registration.Dispose();
                    result.TrySetResult(window.Allowed);
                };
                window.Show();
                window.Activate();
                return result.Task;
            }).Task.Unwrap();

        public Task<(bool Allowed, bool Remember)> ConfirmSshRequestAsync(string keyName, PipeClient client, CancellationToken cancellationToken) =>
            App.Dispatcher.InvokeAsync(() =>
            {
                var result = new TaskCompletionSource<(bool, bool)>();
                var window = new SshAgentConfirmWindow(keyName, client);
                window.Closed += (_, _) => result.TrySetResult((window.Allowed, window.Remember));
                window.Show();
                window.Activate();
                return result.Task;
            }).Task.Unwrap();
    }
}
