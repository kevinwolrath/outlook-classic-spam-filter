using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using SQLitePCL;

namespace SpamFilter.Storage
{
    /// <summary>
    /// Registers the SQLite provider once per process. On Windows the architecture-matching e_sqlite3.dll (x86, x64 or
    /// arm64, i.e. 32-bit or 64-bit Outlook) is located explicitly. Besides the assembly's current location it checks the
    /// original location (CodeBase) and the application base directory, because hosts such as test runners or Office
    /// may load shadow copies of the managed assemblies without the native folder next to them.
    /// </summary>
    public static class SqliteBootstrap
    {
        private static readonly object Gate = new object();
        private static bool _initialized;

        /// <summary>Path of the native library in use on Windows, or null when resolved by the runtime.</summary>
        public static string NativeLibraryPath { get; private set; }

        public static void Initialize()
        {
            lock (Gate)
            {
                if (_initialized) return;
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && TryLoadWindowsLibrary())
                {
                    _initialized = true;
                    return;
                }
                // Elsewhere (and on Windows when no file was found) the runtime resolves "e_sqlite3" itself, e.g. from
                // the runtimes/<rid>/native folder listed in the .NET deps file.
                raw.SetProvider(new SQLite3Provider_e_sqlite3());
                _initialized = true;
            }
        }

        private static bool TryLoadWindowsLibrary()
        {
            string rid, legacy;
            switch (RuntimeInformation.ProcessArchitecture)
            {
                case Architecture.X64:
                    rid = "win-x64";
                    legacy = "x64";
                    break;
                case Architecture.X86:
                    rid = "win-x86";
                    legacy = "x86";
                    break;
                case Architecture.Arm64:
                    rid = "win-arm64";
                    legacy = "arm64";
                    break;
                default:
                    return false;
            }
            foreach (var directory in CandidateDirectories())
            {
                foreach (var path in new[]
                {
                    Path.Combine(directory, "runtimes", rid, "native", "e_sqlite3.dll"),
                    Path.Combine(directory, legacy, "e_sqlite3.dll"),
                    Path.Combine(directory, "e_sqlite3.dll"),
                })
                {
                    if (!File.Exists(path)) continue;
                    var handle = LoadLibraryW(path);
                    if (handle == IntPtr.Zero) continue;
                    SQLite3Provider_dynamic_cdecl.Setup("e_sqlite3", new Win32Exports(handle));
                    raw.SetProvider(new SQLite3Provider_dynamic_cdecl());
                    NativeLibraryPath = path;
                    return true;
                }
            }
            return false;
        }

        private static IEnumerable<string> CandidateDirectories()
        {
            var directories = new List<string>();
            var assembly = typeof(SqliteBootstrap).Assembly;
            Add(directories, () => Path.GetDirectoryName(assembly.Location));
#pragma warning disable SYSLIB0012
            Add(directories, () => Path.GetDirectoryName(new Uri(assembly.CodeBase).LocalPath));
#pragma warning restore SYSLIB0012
            Add(directories, () => AppDomain.CurrentDomain.BaseDirectory);
            Add(directories, () => AppContext.BaseDirectory);
            return directories.Distinct(StringComparer.OrdinalIgnoreCase);
        }

        private static void Add(List<string> list, Func<string> read)
        {
            try
            {
                var value = read();
                if (!string.IsNullOrEmpty(value)) list.Add(value);
            }
            catch (Exception)
            {
                // Some hosts do not provide every location (e.g. dynamic assemblies); the others are still tried.
            }
        }

        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibraryW(string fileName);

        [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string procName);

        private sealed class Win32Exports : IGetFunctionPointer
        {
            private readonly IntPtr _module;

            public Win32Exports(IntPtr module)
            {
                _module = module;
            }

            public IntPtr GetFunctionPointer(string name) => GetProcAddress(_module, name);
        }
    }
}
