using Erapkey.App.Services;
using Erapkey.App.ViewModels.Dialogs;
using Erapkey.Core.Services;
using Erapkey.Core.Services.Browser;
using Erapkey.Desktop.Helpers;
using Erapkey.Desktop.Views.Helpers;
using Erapkey.Desktop.Views.Windows;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Erapkey.Desktop.Services
{
    /// <summary>The WPF side of <see cref="IAppShell"/> and <see cref="IUiDispatcher"/>.</summary>
    internal sealed class WpfAppShell : IAppShell, IUiDispatcher
    {
        private readonly App _app = (App)Application.Current;

        private Dispatcher Dispatcher => _app.Dispatcher;

        public CredentialsCryptoService UnlockedVault => _app.UnlockedVault;

        public void RequestUnlock() => _app.RequestUnlock();

        public void ShowEntry(Guid entryId) => _app.ShowEntry(entryId);

        public void Shutdown() => _app.Shutdown();

        public Task<bool> ConfirmBrowserPairingAsync(BrowserPairingRequest request, CancellationToken cancellationToken)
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
        }

        public Task<(bool Allowed, bool Remember)> ConfirmSshKeyUseAsync(string keyName, PipeClient client)
        {
            var result = new TaskCompletionSource<(bool, bool)>();
            var window = new SshAgentConfirmWindow(keyName, client);
            window.Closed += (_, _) => result.TrySetResult((window.Allowed, window.Remember));
            window.Show();
            window.Activate();
            return result.Task;
        }

        public Task InvokeAsync(Action callback, CancellationToken cancellationToken = default) =>
            Dispatcher.InvokeAsync(callback, DispatcherPriority.Normal, cancellationToken).Task;

        public Task<T> InvokeAsync<T>(Func<T> callback, CancellationToken cancellationToken = default) =>
            Dispatcher.InvokeAsync(callback, DispatcherPriority.Normal, cancellationToken).Task;

        public void Post(Action callback) => Dispatcher.BeginInvoke(callback);
    }

    internal sealed class WpfDialogService : IDialogService
    {
        public Task<DialogChoice> ShowMessageAsync(string header, string content, MessageDialogButtons buttons, string glyph = null) =>
            MessageDialog.ShowAsync(header, content, buttons, glyph);
    }

    /// <summary>Frozen <see cref="System.Windows.Media.ImageSource"/>s, usable from any thread.</summary>
    internal sealed class WpfImageDecoder : IImageDecoder
    {
        public object Decode(byte[] bytes) => ImageSourceHelper.ToImageSource(bytes);
    }
}
