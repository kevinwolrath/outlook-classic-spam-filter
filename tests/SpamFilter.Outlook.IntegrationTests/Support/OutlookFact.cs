using System;
using Xunit;

namespace SpamFilter.Outlook.IntegrationTests.Support
{
    /// <summary>
    /// A fact that only runs on a prepared Windows workstation (SPAMFILTER_IT=1). Otherwise it is reported as Skipped,
    /// never as Passed, so missing Outlook evidence is always visible.
    /// </summary>
    public sealed class OutlookFactAttribute : FactAttribute
    {
        public OutlookFactAttribute()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
            {
                Skip = "Requires Windows with classic Outlook (see docs/INTEGRATION_TESTING.md).";
            }
            else if (Environment.GetEnvironmentVariable("SPAMFILTER_IT") != "1")
            {
                Skip = "Set SPAMFILTER_IT=1 and the SPAMFILTER_IT_* variables to run live Outlook integration tests (docs/INTEGRATION_TESTING.md).";
            }
        }
    }

    [CollectionDefinition("Outlook", DisableParallelization = true)]
    public sealed class OutlookCollection
    {
    }

    internal static class Env
    {
        public static string Require(string name)
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrWhiteSpace(value)) throw new InvalidOperationException("Environment variable " + name + " is required for Outlook integration tests.");
            return value;
        }
    }
}
