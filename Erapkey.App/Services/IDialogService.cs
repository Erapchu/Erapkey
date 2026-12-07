using Erapkey.App.ViewModels.Dialogs;
using System.Threading.Tasks;

namespace Erapkey.App.Services
{
    /// <summary>Message dialogs of the UI.</summary>
    public interface IDialogService
    {
        /// <summary>Shows a message and returns the button the user chose.</summary>
        /// <param name="glyph">Optional Segoe MDL2 Assets glyph.</param>
        Task<DialogChoice> ShowMessageAsync(string header, string content, MessageDialogButtons buttons, string glyph = null);
    }
}
