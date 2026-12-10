using Erapkey.Core.Services.Browser;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Erapkey.Core.Services
{
    /// <summary>
    /// What the browser and SSH backends need from the application: the vault of the current unlock and the questions
    /// to the user. The backends call it from pipe threads; the application moves the calls to its UI thread.
    /// </summary>
    public interface IVaultHost
    {
        /// <summary>The vault service of the current unlock; null while the vault is locked or being locked.</summary>
        Task<CredentialsCryptoService> GetUnlockedVaultAsync(CancellationToken cancellationToken);

        /// <summary>Shows the unlock screen, or brings the vault forward, without waiting for the user.</summary>
        void RequestUnlock();

        /// <summary>Brings the vault forward with the entry selected; asks to unlock first when needed.</summary>
        Task ShowEntryAsync(Guid entryId, CancellationToken cancellationToken);

        /// <summary>Asks the user to allow a browser; false when denied, closed or cancelled.</summary>
        Task<bool> ConfirmBrowserPairingAsync(BrowserPairingRequest request, CancellationToken cancellationToken);

        /// <summary>
        /// Asks whether <paramref name="client"/> may sign with the SSH key named <paramref name="keyName"/>.
        /// <c>Remember</c> keeps the answer until the vault is locked.
        /// </summary>
        Task<(bool Allowed, bool Remember)> ConfirmSshRequestAsync(string keyName, PipeClient client, CancellationToken cancellationToken);
    }
}
