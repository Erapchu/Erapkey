using Erapkey.Core.Localization;
using System.IO;

namespace Erapkey.Desktop.Views.Controls.Entries
{
    /// <summary>File dialog settings for SSH key files; the files themselves are in <see cref="Core.Services.SshKeyFiles"/>.</summary>
    internal static class SshKeyFiles
    {
        public static string Filter =>
            $"{LocalizationManager.Instance["SshKeyFiles"]}|{string.Join(';', Core.Services.SshKeyFiles.Patterns)}|{LocalizationManager.Instance["AllFiles"]}|*.*";

        public static string SshDirectory => Core.Services.SshKeyFiles.SshDirectory;

        public static string Read(string path) => Core.Services.SshKeyFiles.Read(path);
    }
}
