using Microsoft.Extensions.Logging;
using Erapkey.Core.Models;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Erapkey.Core.Services.Browser
{
    /// <summary>
    /// Gives the browser server the entries of the unlocked vault and asks the user to allow a new browser.
    /// While the vault is locked an <c>unlock</c> request shows the unlock screen and waits a minute, as the SSH agent does.
    /// </summary>
    public sealed class BrowserBackend : IBrowserBackend
    {
        private static readonly TimeSpan UnlockWait = TimeSpan.FromMinutes(1);
        private static readonly TimeSpan UnlockPromptInterval = TimeSpan.FromSeconds(30);

        private readonly IVaultHost _host;
        private readonly ILogger<BrowserBackend> _logger;
        private readonly SemaphoreSlim _pairingPrompt = new(1, 1);
        private readonly object _sync = new();
        private DateTime _lastUnlockPrompt = DateTime.MinValue;

        public BrowserBackend(IVaultHost host, ILogger<BrowserBackend> logger)
        {
            _host = host;
            _logger = logger;
        }

        public async Task<IReadOnlyList<Credential>> GetCredentialsAsync(CancellationToken cancellationToken)
        {
            var vault = await _host.GetUnlockedVaultAsync(cancellationToken).ConfigureAwait(false);
            return vault?.Credentials;
        }

        public async Task<bool> UnlockAsync(CancellationToken cancellationToken)
        {
            if (await GetCredentialsAsync(cancellationToken).ConfigureAwait(false) != null)
                return true;

            // An extension that retries must not keep opening the window.
            lock (_sync)
            {
                if (DateTime.UtcNow - _lastUnlockPrompt >= UnlockPromptInterval)
                {
                    _lastUnlockPrompt = DateTime.UtcNow;
                    _logger.LogInformation("The browser extension asks to unlock the vault");
                    _host.RequestUnlock();
                }
            }

            var deadline = DateTime.UtcNow + UnlockWait;
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                if (await GetCredentialsAsync(cancellationToken).ConfigureAwait(false) != null)
                    return true;
            }
            return false;
        }

        public async Task<bool> ConfirmPairingAsync(BrowserPairingRequest request, CancellationToken cancellationToken)
        {
            // One question at a time.
            await _pairingPrompt.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await _host.ConfirmBrowserPairingAsync(request, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _pairingPrompt.Release();
            }
        }

        public Task OpenEntryAsync(Guid entryId, CancellationToken cancellationToken) =>
            _host.ShowEntryAsync(entryId, cancellationToken);
    }
}
