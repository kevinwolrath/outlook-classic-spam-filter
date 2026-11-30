using System;
using System.IO;
using System.Runtime.InteropServices;

namespace SpamFilter.Storage
{
    /// <summary>
    /// Ensures the architecture-matching native SQLite library (e_sqlite3.dll) is loaded on .NET Framework, where the
    /// add-in is hosted inside 32-bit or 64-bit Outlook from a per-user install folder.
    /// </summary>
    internal static class NativeSqliteLoader
    {
        private static readonly object Gate = new object();
        private static bool _attempted;

        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibraryW(string fileName);

        public static void EnsureLoaded()
        {
            lock (Gate)
            {
                if (_attempted) return;
                _attempted = true;
                if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;
                if (!RuntimeInformation.FrameworkDescription.StartsWith(".NET Framework", StringComparison.Ordinal)) return;
                var baseDir = Path.GetDirectoryName(typeof(NativeSqliteLoader).Assembly.Location) ?? AppDomain.CurrentDomain.BaseDirectory;
                string rid;
                switch (RuntimeInformation.ProcessArchitecture)
                {
                    case Architecture.X64:
                        rid = "win-x64";
                        break;
                    case Architecture.X86:
                        rid = "win-x86";
                        break;
                    case Architecture.Arm64:
                        rid = "win-arm64";
                        break;
                    default:
                        return;
                }
                foreach (var candidate in new[]
                {
                    Path.Combine(baseDir, "runtimes", rid, "native", "e_sqlite3.dll"),
                    Path.Combine(baseDir, rid == "win-x64" ? "x64" : rid == "win-x86" ? "x86" : "arm64", "e_sqlite3.dll"),
                })
                {
                    if (File.Exists(candidate) && LoadLibraryW(candidate) != IntPtr.Zero) return;
                }
            }
        }
    }
}
