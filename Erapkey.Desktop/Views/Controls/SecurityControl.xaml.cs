using Erapkey.Desktop.Views.Helpers;
using System.Windows.Controls;
using System.Windows.Navigation;

namespace Erapkey.Desktop.Views.Controls
{
    public partial class SecurityControl : UserControl
    {
        public SecurityControl()
        {
            InitializeComponent();
        }

        private void OpenLink(object sender, RequestNavigateEventArgs e) => ExternalLink.Open(e);
    }
}
