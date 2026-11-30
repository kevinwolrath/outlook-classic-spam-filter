using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using SpamFilter.Core;
using SpamFilter.Core.Processing;

namespace SpamFilter.Outlook.Automation
{
    /// <summary>
    /// COM automation surface exposed through COMAddIn.Object. Used by the live Outlook integration tests and by
    /// administrators' scripts to observe the add-in. It exposes no message content.
    /// </summary>
    [ComVisible(true)]
    [Guid("6C3D8E57-3B0B-4C55-9E2A-0D4E8A7B1F21")]
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface ISpamFilterAutomation
    {
        string GetStatus();

        int RunReconciliation();

        bool WaitForIdle(int timeoutMilliseconds);

        string GetDecision(string internetMessageId);

        void SetAuditOnly(bool auditOnly);

        void SetSpamThreshold(double threshold);

        string RestoreQuarantined(string internetMessageId);

        void SuspendEventProcessing(bool suspend);
    }

    [ComVisible(true)]
    [Guid("A4F1B9C2-77E0-4D7B-8C61-5E2F9D0C3B44")]
    [ClassInterface(ClassInterfaceType.None)]
    public sealed class SpamFilterAutomation : StandardOleMarshalObject, ISpamFilterAutomation
    {
        private readonly Func<AddInController> _controller;

        public SpamFilterAutomation(Func<AddInController> controller)
        {
            _controller = controller;
        }

        private AddInController Controller
        {
            get
            {
                var c = _controller();
                if (c == null || !c.IsStarted) throw new InvalidOperationException("The spam filter is not running: " + c?.StartupError);
                return c;
            }
        }

        public string GetStatus()
        {
            var c = _controller();
            var started = c != null && c.IsStarted;
            var settings = started ? c.GetSettings() : FilterSettings.CreateDefault();
            var members = new List<KeyValuePair<string, object>>
            {
                new KeyValuePair<string, object>("loaded", started),
                new KeyValuePair<string, object>("startupError", c?.StartupError),
                new KeyValuePair<string, object>("version", typeof(SpamFilterAutomation).Assembly.GetName().Version.ToString()),
                new KeyValuePair<string, object>("process64Bit", Environment.Is64BitProcess),
                new KeyValuePair<string, object>("ribbonLoaded", c?.RibbonLoaded ?? false),
                new KeyValuePair<string, object>("autoFiltering", settings.AutoFilteringEnabled),
                new KeyValuePair<string, object>("auditOnly", settings.AuditOnly),
                new KeyValuePair<string, object>("suspiciousThreshold", settings.SuspiciousThreshold),
                new KeyValuePair<string, object>("spamThreshold", settings.SpamThreshold),
                new KeyValuePair<string, object>("imapAccounts", started ? c.Intake.Accounts.Select(a => a.DisplayName).ToList() : new List<string>()),
                new KeyValuePair<string, object>("pendingExtraction", started ? c.Intake.PendingCount : 0),
                new KeyValuePair<string, object>("pendingClassification", started ? c.Pipeline.PendingCount : 0),
                new KeyValuePair<string, object>("totalProcessed", started ? c.Statistics.GetSummary(DateTimeOffset.UtcNow).TotalProcessed : 0),
            };
            return Json.Object(members);
        }

        public int RunReconciliation()
        {
            var c = Controller;
            var queued = c.Intake.Reconcile(null, null);
            c.Intake.Drain();
            return queued;
        }

        /// <summary>Pumps Outlook's message loop until extraction and classification are idle (this runs on the UI thread).</summary>
        public bool WaitForIdle(int timeoutMilliseconds)
        {
            var c = Controller;
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < timeoutMilliseconds)
            {
                c.Intake.Drain();
                System.Windows.Forms.Application.DoEvents();
                if (c.Intake.PendingCount == 0 && c.Pipeline.PendingCount == 0) return true;
                System.Threading.Thread.Sleep(25);
            }
            return false;
        }

        public string GetDecision(string internetMessageId)
        {
            var c = Controller;
            foreach (var account in c.Intake.Accounts)
            {
                var entry = c.Ledger.Get(MessageKey.FromMessageId(internetMessageId, account.StoreId));
                if (entry == null) continue;
                return Json.Object(new[]
                {
                    new KeyValuePair<string, object>("state", entry.State.ToString()),
                    new KeyValuePair<string, object>("verdict", entry.Verdict?.ToString()),
                    new KeyValuePair<string, object>("score", entry.Score),
                    new KeyValuePair<string, object>("action", entry.Action.ToString()),
                    new KeyValuePair<string, object>("attempts", entry.Attempts),
                    new KeyValuePair<string, object>("updatedAt", entry.UpdatedAt.ToString("o", System.Globalization.CultureInfo.InvariantCulture)),
                });
            }
            return string.Empty;
        }

        public void SetAuditOnly(bool auditOnly) => Controller.UpdateSettings(s => s.AuditOnly = auditOnly);

        public void SetSpamThreshold(double threshold) => Controller.UpdateSettings(s => s.SpamThreshold = threshold);

        public string RestoreQuarantined(string internetMessageId)
        {
            var c = Controller;
            var keys = new HashSet<string>(c.Intake.Accounts.Select(a => MessageKey.FromMessageId(internetMessageId, a.StoreId)), StringComparer.Ordinal);
            var record = c.Quarantine.List().FirstOrDefault(r => keys.Contains(r.MessageKey));
            if (record == null) return RestoreOutcome.NotFound.ToString();
            return c.Restore(record.Id, trainAsLegitimate: false).ToString();
        }

        public void SuspendEventProcessing(bool suspend) => Controller.Intake.EventsSuspended = suspend;
    }
}
