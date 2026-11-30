using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>Guards the frozen acceptance contract: every frozen file must match acceptance/contract.lock.</summary>
    public class ContractIntegrityTests
    {
        [Fact]
        public void FrozenAcceptanceFilesAreUnchanged()
        {
            var lockPath = RepoPaths.Combine("acceptance", "contract.lock");
            var entries = File.ReadAllLines(lockPath)
                .Where(l => l.Length > 0 && !l.StartsWith("#", StringComparison.Ordinal))
                .Select(l => l.Split(new[] { "  " }, 2, StringSplitOptions.None))
                .ToList();
            Assert.True(entries.Count > 40, "contract.lock must list the frozen files");
            foreach (var entry in entries)
            {
                var path = RepoPaths.Combine(entry[1].Split('/'));
                Assert.True(File.Exists(path), "frozen file missing: " + entry[1]);
                var normalized = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
                using var sha = SHA256.Create();
                var hash = BitConverter.ToString(sha.ComputeHash(new UTF8Encoding(false).GetBytes(normalized))).Replace("-", "").ToLowerInvariant();
                Assert.True(entry[0] == hash, "frozen file modified: " + entry[1]);
            }
        }
    }
}
