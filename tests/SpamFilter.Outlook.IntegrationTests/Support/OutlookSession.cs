using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace SpamFilter.Outlook.IntegrationTests.Support
{
    /// <summary>
    /// Drives a running classic Outlook through COM (late bound) and the add-in's automation object.
    /// SPAMFILTER_IT_ACCOUNT names the IMAP test account (display name or SMTP address) as configured in Outlook.
    /// </summary>
    public sealed class OutlookSession : IDisposable
    {
        private const string InternetMessageIdTag = "http://schemas.microsoft.com/mapi/proptag/0x1035001F";
        private readonly dynamic _app;
        private readonly dynamic _addin;
        private readonly dynamic _store;

        private OutlookSession(dynamic app, dynamic addin, dynamic store)
        {
            _app = app;
            _addin = addin;
            _store = store;
        }

        public static OutlookSession Attach(int timeoutSeconds = 180)
        {
            var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
            if (Process.GetProcessesByName("OUTLOOK").Length == 0) Process.Start(new ProcessStartInfo("outlook.exe") { UseShellExecute = true });
            Exception last = null;
            while (DateTime.UtcNow < deadline)
            {
                try
                {
                    dynamic app = Marshal.GetActiveObject("Outlook.Application");
                    dynamic addin = app.COMAddIns.Item("SpamFilter.Outlook");
                    if (addin.Connect && addin.Object != null)
                    {
                        return new OutlookSession(app, addin, FindStore(app, Env.Require("SPAMFILTER_IT_ACCOUNT")));
                    }
                }
                catch (Exception ex)
                {
                    last = ex;
                }
                Thread.Sleep(2000);
            }
            throw new TimeoutException("Outlook or the SpamFilter add-in did not become available.", last);
        }

        public static void Restart()
        {
            try
            {
                dynamic app = Marshal.GetActiveObject("Outlook.Application");
                app.Quit();
            }
            catch (COMException)
            {
            }
            var deadline = DateTime.UtcNow.AddSeconds(90);
            while (Process.GetProcessesByName("OUTLOOK").Length > 0 && DateTime.UtcNow < deadline) Thread.Sleep(1000);
            foreach (var p in Process.GetProcessesByName("OUTLOOK")) p.Kill();
            Process.Start(new ProcessStartInfo("outlook.exe") { UseShellExecute = true });
        }

        private static dynamic FindStore(dynamic app, string accountName)
        {
            dynamic accounts = app.Session.Accounts;
            for (var i = 1; i <= (int)accounts.Count; i++)
            {
                dynamic account = accounts.Item(i);
                string display = account.DisplayName;
                string smtp = account.SmtpAddress;
                if (string.Equals(display, accountName, StringComparison.OrdinalIgnoreCase) || string.Equals(smtp, accountName, StringComparison.OrdinalIgnoreCase))
                {
                    return account.DeliveryStore;
                }
            }
            throw new InvalidOperationException("Outlook account '" + accountName + "' not found.");
        }

        private dynamic Automation => _addin.Object;

        public bool IsAddInConnected => (bool)_addin.Connect;

        public JsonElement Status() => JsonDocument.Parse((string)Automation.GetStatus()).RootElement.Clone();

        public void SetAuditOnly(bool auditOnly) => Automation.SetAuditOnly(auditOnly);

        public void SetSpamThreshold(double value) => Automation.SetSpamThreshold(value);

        public void SuspendEvents(bool suspend) => Automation.SuspendEventProcessing(suspend);

        public int RunReconciliation() => (int)Automation.RunReconciliation();

        public bool WaitIdle(TimeSpan timeout) => (bool)Automation.WaitForIdle((int)timeout.TotalMilliseconds);

        public void TriggerSendReceive() => _app.Session.SendAndReceive(false);

        public string Restore(string messageId) => (string)Automation.RestoreQuarantined(messageId);

        public JsonElement? TryDecision(string messageId)
        {
            string json = Automation.GetDecision(messageId);
            if (string.IsNullOrEmpty(json)) return null;
            return JsonDocument.Parse(json).RootElement.Clone();
        }

        public JsonElement Decision(string messageId) => TryDecision(messageId) ?? throw new InvalidOperationException("No decision recorded for " + messageId);

        public JsonElement WaitForDecision(string messageId, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                // Waits for automatic processing only (events, end-of-sync and periodic scans); nothing is forced here.
                var decision = TryDecision(messageId);
                if (decision.HasValue && decision.Value.GetProperty("state").GetString() != "Failed") return decision.Value;
                WaitIdle(TimeSpan.FromSeconds(5));
                Thread.Sleep(1000);
            }
            throw new TimeoutException("No decision for " + messageId + " within " + timeout);
        }

        public bool WaitForItemInInbox(string messageId, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                if (FindItem(InboxFolder(), messageId) != null) return true;
                Thread.Sleep(2000);
            }
            return false;
        }

        private dynamic InboxFolder() => _store.GetDefaultFolder(6);

        public string InboxFolderPath() => (string)InboxFolder().FolderPath;

        public string QuarantineFolderPath()
        {
            var status = Status();
            dynamic root = _store.GetRootFolder();
            foreach (var name in new[] { "Junk", "Junk E-mail", "Junk Email", "Spam", "Junk Mail" })
            {
                try
                {
                    dynamic folder = root.Folders.Item(name);
                    if (folder != null) return (string)folder.FolderPath;
                }
                catch (COMException)
                {
                }
            }
            try
            {
                return (string)_store.GetDefaultFolder(23).FolderPath;
            }
            catch (COMException)
            {
                throw new InvalidOperationException("The test account has no junk folder. Status: " + status);
            }
        }

        public string FindFolderPathOf(string messageId)
        {
            foreach (var path in new[] { InboxFolderPath(), QuarantineFolderPath() })
            {
                dynamic folder = path == InboxFolderPath() ? InboxFolder() : FolderByPath(path);
                if (FindItem(folder, messageId) != null) return path;
            }
            return null;
        }

        private dynamic FolderByPath(string path)
        {
            dynamic root = _store.GetRootFolder();
            var name = path.Split('\\').Last();
            return root.Folders.Item(name);
        }

        private static dynamic FindItem(dynamic folder, string messageId)
        {
            dynamic items = folder.Items;
            dynamic item = items.GetFirst();
            var wanted = messageId.Trim().Trim('<', '>');
            while (item != null)
            {
                try
                {
                    string mid = item.PropertyAccessor.GetProperty(InternetMessageIdTag);
                    if (string.Equals((mid ?? string.Empty).Trim().Trim('<', '>'), wanted, StringComparison.OrdinalIgnoreCase)) return item;
                }
                catch (COMException)
                {
                }
                item = items.GetNext();
            }
            return null;
        }

        /// <summary>Content fingerprint used to prove a restored message is intact.</summary>
        public string Fingerprint(string messageId)
        {
            dynamic item = FindItem(InboxFolder(), messageId) ?? FindItem(FolderByPath(QuarantineFolderPath()), messageId);
            if (item == null) throw new InvalidOperationException("Message not found: " + messageId);
            var sb = new StringBuilder();
            sb.Append((string)item.Subject).Append('\n').Append((string)item.SenderEmailAddress).Append('\n').Append((string)item.Body).Append('\n').Append((string)item.HTMLBody).Append('\n');
            dynamic attachments = item.Attachments;
            for (var i = 1; i <= (int)attachments.Count; i++)
            {
                dynamic a = attachments.Item(i);
                sb.Append((string)a.FileName).Append(':').Append((int)a.Size).Append('\n');
            }
            using (var sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()))).Replace("-", string.Empty);
            }
        }

        public void Dispose()
        {
            // COM references are released by the runtime; Outlook keeps running for the next test.
        }
    }
}
