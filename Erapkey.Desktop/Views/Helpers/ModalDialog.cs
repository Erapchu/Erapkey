using Erapkey.Desktop.Views.Controls;
using Erapkey.Desktop.Views.Windows;
using System.Threading.Tasks;
using System.Windows;

namespace Erapkey.Desktop.Views.Helpers
{
    internal static class ModalDialog
    {
        /// <summary>
        /// Shows a dialog card inside the main window.
        /// </summary>
        /// <param name="dialog">The card; read its result after the task completes.</param>
        /// <param name="focusReturn">Element focused after the dialog closes; defaults to the currently focused element.</param>
        /// <returns>A task that completes when the dialog closes. Completes at once, without showing anything,
        /// when the vault is locked or the main window already shows another modal: treat that as cancelled.</returns>
        public static Task ShowAsync(IModalDialog dialog, FrameworkElement focusReturn = null) =>
            Application.Current.MainWindow is MainWindow { Vault: { } vault }
                ? vault.ShowDialogAsync(dialog, focusReturn)
                : Task.CompletedTask;
    }
}
