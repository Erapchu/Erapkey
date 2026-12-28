using Erapkey.Core.Localization;
using Erapkey.Desktop.ViewModels.Dialogs;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Navigation;

namespace Erapkey.Desktop.Views.Helpers
{
    /// <summary>Opens a hyperlink of the application in the default browser.</summary>
    internal static class ExternalLink
    {
        public static void Open(RequestNavigateEventArgs e)
        {
            e.Handled = true;
            try
            {
                Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Win32Exception)
            {
                var localization = LocalizationManager.Instance;
                _ = MessageDialog.ShowAsync(localization["Error"], localization["AboutOpenLinkFailed"], MessageDialogButtons.OK);
            }
        }
    }
}
