using System.Runtime.CompilerServices;

namespace SpamFilter.Tests.TestSupport
{
    /// <summary>
    /// Registers the SQLite provider before any test runs, including tests that open a raw SqliteConnection before
    /// touching SpamFilter.Storage (the frozen REQ-22 upgrade test builds its v1 database that way).
    /// </summary>
    internal static class SqliteTestInitializer
    {
        [ModuleInitializer]
        internal static void Initialize() => SpamFilter.Storage.SqliteBootstrap.Initialize();
    }
}

#if !NET
namespace System.Runtime.CompilerServices
{
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    internal sealed class ModuleInitializerAttribute : Attribute
    {
    }
}
#endif
