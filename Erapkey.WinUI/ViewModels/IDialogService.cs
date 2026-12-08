using Erapkey.Core.Models;

namespace Erapkey.WinUI.ViewModels;

/// <summary>What view models ask of the window: dialogs and status messages.</summary>
public interface IDialogService
{
    /// <summary>Adds a group (<paramref name="group"/> is null) or edits one. Null when cancelled.</summary>
    Task<PasswordGroup?> EditGroupAsync(PasswordGroup? group);

    /// <summary>Shows the editor of <see cref="PasswordsViewModel.Draft"/> until it is saved or dropped.</summary>
    Task EditEntryAsync(PasswordsViewModel passwords);

    Task<bool> ConfirmAsync(string title, string message, string primaryButton);

    void ShowStatus(string message);

    /// <summary>Copies through the Windows clipboard (kept out of history, cleared after 30 s) and says so.</summary>
    void Copy(string text);
}
