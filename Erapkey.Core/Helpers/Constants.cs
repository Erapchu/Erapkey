using System;
using System.IO;
using System.Threading;

namespace Erapkey.Core.Helpers
{
    public static class Constants
    {
        /// <summary>
        /// Debug builds are a separate instance: their own data folder, pipes, mutex and native messaging host,
        /// so they can run next to the installed application without touching its vault (docs/browser-extension.md#development).
        /// </summary>
#if DEBUG
        public const bool IsDevBuild = true;
#else
        public const bool IsDevBuild = false;
#endif

        /// <summary>Appended to names shared between processes: pipes, the mutex, the interprocess window.</summary>
        public const string InstanceSuffix = IsDevBuild ? "-dev" : "";

        public const string InterprocessWindowName = "HiddenInterprocessWindow" + InstanceSuffix;
        public const string SingleInstanceMutexName = "Erapkey_CBD9AADE-1A82-48A2-9F7F-4F0EAAABEA30" + InstanceSuffix;
        public const string ProcessName = "Erapkey";
        public const string AppName = "Erapkey";
        public const string DataDirectoryName = IsDevBuild ? AppName + ".Dev" : AppName;
        /// <summary>Name shown where both instances may appear side by side, such as the tray.</summary>
        public const string DisplayName = IsDevBuild ? AppName + " (Dev)" : AppName;
        public const string PasswordsFileName = "erapkey.dat";
        public const string CommonSettingsFileName = "commonSettings.json";
        public const string CacheDirectoryName = "Cache";
        public const string BackupsDirectoryName = "Backups";

        private static readonly DataDirectory _dataDirectory = new(GetDefaultDataDirectoryPath);

        /// <summary>
        /// Sets the data folder of a host that has no LocalApplicationData of its own (the iPhone app passes a folder
        /// inside its container). Must be called before any path below is read; Windows never calls it.
        /// </summary>
        /// <exception cref="InvalidOperationException">A path was already read or the folder was already set.</exception>
        public static void ConfigureDataDirectory(string path) => _dataDirectory.Configure(path);

        public static string LocalAppDataDirectoryPath => _dataDirectory.Path;
        public static string LogsDirectoryPath => Path.Combine(LocalAppDataDirectoryPath, "Logs");
        public static string PasswordsFilePath => Path.Combine(LocalAppDataDirectoryPath, PasswordsFileName);
        public static string CommonSettingsFilePath => Path.Combine(LocalAppDataDirectoryPath, CommonSettingsFileName);
        public static string CacheDirectoryPath => Path.Combine(LocalAppDataDirectoryPath, CacheDirectoryName);
        public static string BackupsDirectoryPath => Path.Combine(LocalAppDataDirectoryPath, BackupsDirectoryName);

        private static string GetDefaultDataDirectoryPath()
        {
#if DEBUG
            // Tests and screenshots run on a throwaway vault, away from the developer's own Dev vault.
            if (Environment.GetEnvironmentVariable("ERAPKEY_DATA_DIR") is { Length: > 0 } testDirectory)
                return Path.GetFullPath(testDirectory);
#endif
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DataDirectoryName);
        }

        public static void EnsurePaths()
        {
            //CreateIfNotExists(RoamingAppDataDirectoryPath);
            CreateIfNotExists(LocalAppDataDirectoryPath);
            CreateIfNotExists(CacheDirectoryPath);
        }

        private static void CreateIfNotExists(string path)
        {
            var dirInfo = new DirectoryInfo(path);
            if (!dirInfo.Exists)
            {
                dirInfo.Create();
            }
        }
    }

    /// <summary>
    /// The data folder: the default one, computed on first read, or one set by the host before that read.
    /// Once read it never changes, so every service of the process uses the same vault.
    /// </summary>
    internal sealed class DataDirectory(Func<string> getDefault)
    {
        private readonly object _gate = new();
        private string _path;

        public string Path
        {
            get
            {
                if (Volatile.Read(ref _path) is { } path)
                    return path;
                lock (_gate)
                    return _path ??= getDefault();
            }
        }

        public void Configure(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            var fullPath = System.IO.Path.GetFullPath(path);
            lock (_gate)
            {
                if (_path is not null)
                    throw new InvalidOperationException("The data folder was already read or set; configure it before first use.");
                Volatile.Write(ref _path, fullPath);
            }
        }
    }
}
