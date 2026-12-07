using Erapkey.Core.Services;
using Erapkey.Core.Services.Browser;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Erapkey.App.Services
{
    /// <summary>
    /// What the background services (browser, SSH agent, updates) need from the application's UI.
    /// Call every member on the UI thread (<see cref="IUiDispatcher"/>).
    /// </summary>
    public interface IAppShell
    {
        /// <summary>The vault of the current unlock; null while the vault is locked.</summary>
        CredentialsCryptoService UnlockedVault { get; }

        /// <summary>Shows the unlock window (or the vault, if it is open).</summary>
        void RequestUnlock();

        /// <summary>Shows the vault with the entry selected.</summary>
        void ShowEntry(Guid entryId);

        /// <summary>Asks the user to allow a new browser; false when declined or cancelled.</summary>
        Task<bool> ConfirmBrowserPairingAsync(BrowserPairingRequest request, CancellationToken cancellationToken);

        /// <summary>Asks the user to allow a program to use an SSH key, and whether to remember the answer until the lock.</summary>
        Task<(bool Allowed, bool Remember)> ConfirmSshKeyUseAsync(string keyName, PipeClient client);

        /// <summary>Ends the application normally.</summary>
        void Shutdown();
    }
}
