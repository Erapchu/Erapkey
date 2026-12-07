using System.Threading.Tasks;

namespace Erapkey.Windows.WindowsHello
{
    /// <summary>The Windows Hello switch of the application settings, which <see cref="WindowsHelloUnlock"/> reads and saves.</summary>
    public interface IWindowsHelloSettings
    {
        bool WindowsHelloEnabled { get; }

        /// <summary>Changes the setting and saves the settings file.</summary>
        Task SetWindowsHelloEnabledAsync(bool enabled);
    }
}
