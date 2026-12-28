using Erapkey.Desktop.Views.Helpers;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Navigation;

namespace Erapkey.Desktop.Views.Controls
{
    public partial class AboutControl : UserControl
    {
        public static string AppVersion { get; } = typeof(AboutControl).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion.Split('+', 2)[0];

        public AboutControl()
        {
            InitializeComponent();
        }

        private void OpenLink(object sender, RequestNavigateEventArgs e) => ExternalLink.Open(e);
    }
}
