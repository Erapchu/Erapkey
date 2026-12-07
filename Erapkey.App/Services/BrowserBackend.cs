using Microsoft.Extensions.Logging;
using Erapkey.Core.Models;
using Erapkey.Core.Services.Browser;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Erapkey.App.Services
{
    /// <summary>
    /// Gives the browser server the entries of the unlocked vault and asks the user to allow a new browser.
    /// While the vault is locked an <c>unlock</c> request shows the unlock window and waits a minute, as the SSH agent does.
    /// </summary>
    internal sealed class BrowserBackend : IBrowserBackend
    {
        private static readonly TimeSpan UnlockWait = TimeSpan.FromMinutes(1);
        private static readonly TimeSpan UnlockPromptInterval = TimeSpan.FromSeconds(30);

        private readonly IAppShell _shell;
        private readonly IUiDispatcher _ui;
        private readonly ILogger<BrowserBackend> _logger;
        private readonly SemaphoreSlim _pairingPrompt = new(1, 1);
        private DateTime _lastUnlockPrompt = DateTime.MinValue;

        public BrowserBackend(IAppShell shell, IUiDispatcher ui, ILogger<BrowserBackend> logger)
        {
            _shell = shell;
            _ui = ui;
            _logger = logger;
        }

        public async Task<IReadOnlyList<Credential>> GetCredentialsAsync(CancellationToken cancellationToken)
        {
            var vault = await _ui.InvokeAsync(() => _shell.UnlockedVault, cancellationToken);
            return vault?.Credentials;
        }

        public async Task<bool> UnlockAsync(CancellationToken cancellationToken)
        {
            if (await GetCredentialsAsync(cancellationToken) != null)
                return true;

            await _ui.InvokeAsync(() =>
            {
                // An extension that retries must not keep opening the window.
                if (DateTime.UtcNow - _lastUnlockPrompt < UnlockPromptInterval)
                    return;

                _lastUnlockPrompt = DateTime.UtcNow;
                _logger.LogInformation("The browser extension asks to unlock the vault");
                _shell.RequestUnlock();
            }, cancellationToken);

            var deadline = DateTime.UtcNow + UnlockWait;
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(500, cancellationToken);
                if (await GetCredentialsAsync(cancellationToken) != null)
                    return true;
            }
            return false;
        }

        public async Task<bool> ConfirmPairingAsync(BrowserPairingRequest request, CancellationToken cancellationToken)
        {
            // One question at a time.
            await _pairingPrompt.WaitAsync(cancellationToken);
            try
            {
                return await _ui.InvokeAsync(() => _shell.ConfirmBrowserPairingAsync(request, cancellationToken), cancellationToken).Unwrap();
            }
            finally
            {
                _pairingPrompt.Release();
            }
        }

        public async Task OpenEntryAsync(Guid entryId, CancellationToken cancellationToken)
        {
            await _ui.InvokeAsync(() => _shell.ShowEntry(entryId), cancellationToken);
        }
    }
}
