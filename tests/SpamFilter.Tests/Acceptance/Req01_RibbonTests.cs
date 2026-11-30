using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>REQ-01 (static part): the shipped Ribbon XML declares the native "Spam Filter" group and controls.
    /// The live load check is OutlookAddInTests.Req01_AddInIsConnectedAndRibbonLoaded (Windows + Outlook).</summary>
    public class Req01_RibbonTests
    {
        private static readonly XNamespace Ns = "http://schemas.microsoft.com/office/2009/07/customui";
        private static readonly string[] RequiredLabels =
        {
            "Mark as Spam", "Not Spam", "Block Sender", "Trust Sender", "Scan Inbox",
            "Train from Folder", "Quarantine", "Settings", "Statistics"
        };

        private static XDocument LoadRibbon() =>
            XDocument.Load(RepoPaths.Combine("src", "SpamFilter.Outlook", "Ribbon", "SpamFilterRibbon.xml"));

        [Fact]
        public void Req01_RibbonDeclaresSpamFilterGroupOnOutlookMailTab()
        {
            var doc = LoadRibbon();
            Assert.Equal(Ns + "customUI", doc.Root.Name);
            var tab = doc.Descendants(Ns + "tab").Single(t => (string)t.Attribute("idMso") == "TabMail");
            var group = tab.Elements(Ns + "group").Single(g => (string)g.Attribute("label") == "Spam Filter");
            var labels = group.Descendants().Where(e => e.Attribute("label") != null)
                .Select(e => (string)e.Attribute("label")).ToList();
            foreach (var required in RequiredLabels)
            {
                Assert.Contains(required, labels);
            }
        }

        [Fact]
        public void Req01_ContextMenusExposeSpamAndLegitimateActionsForSingleAndMultipleSelection()
        {
            var doc = LoadRibbon();
            foreach (var menuId in new[] { "ContextMenuMailItem", "ContextMenuMultipleItems" })
            {
                var menu = doc.Descendants(Ns + "contextMenu").Single(m => (string)m.Attribute("idMso") == menuId);
                var labels = menu.Descendants().Select(e => (string)e.Attribute("label")).Where(l => l != null).ToList();
                Assert.Contains("Mark as Spam", labels);
                Assert.Contains("Not Spam", labels);
            }
        }

        [Fact]
        public void Req01_EveryRibbonCallbackIsImplemented()
        {
            var doc = LoadRibbon();
            var source = File.ReadAllText(RepoPaths.Combine("src", "SpamFilter.Outlook", "Ribbon", "SpamFilterRibbon.cs"));
            var callbacks = doc.Descendants()
                .SelectMany(e => e.Attributes())
                .Where(a => a.Name.LocalName == "onAction" || a.Name.LocalName == "getImage" || a.Name.LocalName == "getEnabled" || a.Name.LocalName == "onLoad")
                .Select(a => a.Value)
                .Distinct()
                .ToList();
            Assert.NotEmpty(callbacks);
            foreach (var callback in callbacks)
            {
                Assert.Matches(new Regex(@"public\s+\w+\s+" + Regex.Escape(callback) + @"\s*\("), source);
            }
        }
    }
}
