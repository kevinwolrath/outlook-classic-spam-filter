using System;
using System.IO;

namespace SpamFilter.Storage
{
    /// <summary>Per-user data locations (%LOCALAPPDATA%\SpamFilter). Installer upgrades and uninstalls never touch them.</summary>
    public sealed class AppDataPaths
    {
        public AppDataPaths(string root)
        {
            Root = root ?? throw new ArgumentNullException(nameof(root));
        }

        public static AppDataPaths Default
        {
            get
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(local)) local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local");
                return new AppDataPaths(Path.Combine(local, "SpamFilter"));
            }
        }

        public string Root { get; }

        public string DatabasePath => Path.Combine(Root, "spamfilter.db");

        public string LogDirectory => Path.Combine(Root, "logs");

        public string BackupDirectory => Path.Combine(Root, "backups");
    }
}
