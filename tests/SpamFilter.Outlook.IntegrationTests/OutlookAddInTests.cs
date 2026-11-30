using System;
using System.IO;
using System.Text.Json;
using SpamFilter.Outlook.IntegrationTests.Support;
using Xunit;

namespace SpamFilter.Outlook.IntegrationTests
{
    /// <summary>
    /// Live Outlook integration tests (evidence level O). They drive a running classic Outlook through COM, talk to the
    /// installed add-in through its COM automation object (COMAddIn.Object) and deliver real messages into the IMAP test
    /// mailbox with IMAP APPEND. Required environment: see docs/INTEGRATION_TESTING.md.
    /// </summary>
    [Collection("Outlook")]
    public class OutlookAddInTests
    {
        private static readonly TimeSpan SyncTimeout = TimeSpan.FromMinutes(3);

        [OutlookFact]
        public void Req01_AddInIsConnectedAndRibbonLoaded()
        {
            using var outlook = OutlookSession.Attach();
            Assert.True(outlook.IsAddInConnected, "COMAddIn 'SpamFilter.Outlook' is not connected (check LoadBehavior and disabled items)");
            var status = outlook.Status();
            Assert.True(status.GetProperty("loaded").GetBoolean());
            Assert.True(status.GetProperty("ribbonLoaded").GetBoolean(), "Ribbon onLoad callback was not invoked");
            Assert.True(status.GetProperty("imapAccounts").GetArrayLength() >= 1);
        }

        [OutlookFact]
        public void Req02_NewImapMessageIsClassified()
        {
            using var outlook = OutlookSession.Attach();
            outlook.SetAuditOnly(true);
            var messageId = ImapTestMailbox.FromEnvironment().AppendFixture("corpus/test/ham-01-meeting-reply.eml");
            outlook.TriggerSendReceive();

            var decision = outlook.WaitForDecision(messageId, SyncTimeout);
            Assert.Equal("Completed", decision.GetProperty("state").GetString());
            Assert.Equal("Legitimate", decision.GetProperty("verdict").GetString());
        }

        [OutlookFact]
        public void Req04_SpamMovedToImapJunk()
        {
            using var outlook = OutlookSession.Attach();
            outlook.SetAuditOnly(false);
            try
            {
                var messageId = ImapTestMailbox.FromEnvironment().AppendFixture("corpus/test/spam-02-invoice-exe.eml");
                outlook.TriggerSendReceive();
                var decision = outlook.WaitForDecision(messageId, SyncTimeout);
                Assert.Equal("Spam", decision.GetProperty("verdict").GetString());
                Assert.Equal("Quarantined", decision.GetProperty("action").GetString());
                Assert.True(outlook.WaitIdle(SyncTimeout));
                Assert.Equal(outlook.QuarantineFolderPath(), outlook.FindFolderPathOf(messageId));
            }
            finally
            {
                outlook.SetAuditOnly(true);
            }
        }

        [OutlookFact]
        public void Req07_SettingsSurviveRestart()
        {
            using (var outlook = OutlookSession.Attach())
            {
                outlook.SetAuditOnly(false);
                outlook.SetAuditOnly(true);
                outlook.SetSpamThreshold(87);
            }
            OutlookSession.Restart();
            using (var outlook = OutlookSession.Attach())
            {
                var status = outlook.Status();
                Assert.True(status.GetProperty("auditOnly").GetBoolean());
                Assert.Equal(87, status.GetProperty("spamThreshold").GetDouble());
                outlook.SetSpamThreshold(85);
            }
        }

        [OutlookFact]
        public void Req12_RestoreFromJunkIntact()
        {
            using var outlook = OutlookSession.Attach();
            outlook.SetAuditOnly(false);
            try
            {
                var messageId = ImapTestMailbox.FromEnvironment().AppendFixture("corpus/test/spam-01-m365-phish.eml");
                outlook.TriggerSendReceive();
                outlook.WaitForDecision(messageId, SyncTimeout);
                Assert.True(outlook.WaitIdle(SyncTimeout));
                var before = outlook.Fingerprint(messageId);

                Assert.Equal("Restored", outlook.Restore(messageId));
                Assert.True(outlook.WaitIdle(SyncTimeout));
                Assert.Equal(outlook.InboxFolderPath(), outlook.FindFolderPathOf(messageId));
                Assert.Equal(before, outlook.Fingerprint(messageId));

                outlook.RunReconciliation();
                Assert.True(outlook.WaitIdle(SyncTimeout));
                Assert.Equal(outlook.InboxFolderPath(), outlook.FindFolderPathOf(messageId));
            }
            finally
            {
                outlook.SetAuditOnly(true);
            }
        }

        [OutlookFact]
        public void Req14_RepeatedSyncDoesNotReprocess()
        {
            using var outlook = OutlookSession.Attach();
            var messageId = ImapTestMailbox.FromEnvironment().AppendFixture("corpus/test/ham-02-supplier-invoice.eml");
            outlook.TriggerSendReceive();
            var first = outlook.WaitForDecision(messageId, SyncTimeout);
            var processedBefore = outlook.Status().GetProperty("totalProcessed").GetInt32();

            outlook.TriggerSendReceive();
            outlook.RunReconciliation();
            outlook.RunReconciliation();
            Assert.True(outlook.WaitIdle(SyncTimeout));

            Assert.Equal(processedBefore, outlook.Status().GetProperty("totalProcessed").GetInt32());
            Assert.Equal(first.GetProperty("updatedAt").GetString(), outlook.Decision(messageId).GetProperty("updatedAt").GetString());
        }

        [OutlookFact]
        public void Req15_ReconciliationFindsMissedMessages()
        {
            using var outlook = OutlookSession.Attach();
            outlook.SuspendEvents(true);
            string messageId;
            try
            {
                messageId = ImapTestMailbox.FromEnvironment().AppendFixture("corpus/test/ham-07-retailer-html.eml");
                outlook.TriggerSendReceive();
                Assert.True(outlook.WaitForItemInInbox(messageId, SyncTimeout));
                Assert.Null(outlook.TryDecision(messageId));
            }
            finally
            {
                outlook.SuspendEvents(false);
            }
            Assert.True(outlook.RunReconciliation() >= 1);
            var decision = outlook.WaitForDecision(messageId, SyncTimeout);
            Assert.Equal("Completed", decision.GetProperty("state").GetString());
        }

        [OutlookFact]
        public void Req17_AuditModeDoesNotMove()
        {
            using var outlook = OutlookSession.Attach();
            outlook.SetAuditOnly(true);
            var messageId = ImapTestMailbox.FromEnvironment().AppendFixture("corpus/test/spam-03-obfuscated.eml");
            outlook.TriggerSendReceive();
            var decision = outlook.WaitForDecision(messageId, SyncTimeout);
            Assert.Equal("Spam", decision.GetProperty("verdict").GetString());
            Assert.Equal("AuditOnly", decision.GetProperty("action").GetString());
            Assert.True(outlook.WaitIdle(SyncTimeout));
            Assert.Equal(outlook.InboxFolderPath(), outlook.FindFolderPathOf(messageId));
        }
    }
}
