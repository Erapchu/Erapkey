using System.Threading.Tasks;

namespace Erapkey.Core.Settings
{
    /// <summary>The Windows Hello switch of the application settings, which WindowsHelloUnlock (Erapkey.Windows) reads and saves.</summary>
    public interface IWindowsHelloSettings
    {
        bool WindowsHelloEnabled { get; }

        /// <summary>Changes the setting and saves the settings file.</summary>
        Task SetWindowsHelloEnabledAsync(bool enabled);
    }
}
