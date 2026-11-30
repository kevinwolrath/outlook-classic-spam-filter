using System;
using System.Linq;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Diagnostics;
using SpamFilter.Core.Training;

namespace SpamFilter.Core.Processing
{
    public enum FeedbackOutcome
    {
        Done = 0,
        MovedToQuarantine = 1,
        Restored = 2,
        NoQuarantineFolder = 3,
        Refused = 4,
        Failed = 5,
    }

    /// <summary>
    /// "Mark as Spam" / "Not Spam" from the Ribbon, context menu or quarantine window. Training is thread-safe and may run
    /// in the background (<see cref="Train"/>); the mailbox part (<see cref="ApplyMailboxAction"/>) runs on the mailbox thread.
    /// </summary>
    public sealed class FeedbackService
    {
        private readonly PipelineContext _ctx;
        private readonly Trainer _trainer;
        private readonly QuarantineService _quarantine;

        public FeedbackService(PipelineContext context, Trainer trainer, QuarantineService quarantine)
        {
            _ctx = context ?? throw new ArgumentNullException(nameof(context));
            _trainer = trainer ?? throw new ArgumentNullException(nameof(trainer));
            _quarantine = quarantine ?? throw new ArgumentNullException(nameof(quarantine));
        }

        /// <summary>Records the user's decision and trains. Safe on any thread.</summary>
        public TrainResult Train(MessageSnapshot snapshot, TrainingLabel label)
        {
            var previous = _ctx.Ledger.Get(snapshot.MessageKey);
            _ctx.Ledger.SetUserOverride(snapshot.MessageKey, label);
            var result = _trainer.Train(snapshot.Message, snapshot.MessageKey, label, "user");
            var wasFlagged = previous?.Verdict.HasValue == true && previous.Verdict.Value != Verdict.Legitimate;
            if (label == TrainingLabel.Legitimate && (wasFlagged || IsInQuarantine(snapshot)))
            {
                _ctx.Statistics.RecordCorrection(snapshot.MessageKey, previous?.Verdict, label);
            }
            else if (label == TrainingLabel.Spam && previous?.Verdict == Verdict.Legitimate)
            {
                _ctx.Statistics.RecordCorrection(snapshot.MessageKey, previous.Verdict, label);
            }
            _ctx.Log.Write(DiagnosticLevel.Info, "UserTrained", Redact.Key(snapshot.MessageKey) + " " + label + " " + result);
            return result;
        }

        private bool IsInQuarantine(MessageSnapshot snapshot) =>
            _ctx.Quarantine.List().Any(r => r.MessageKey == snapshot.MessageKey);

        /// <summary>Moves spam to the account's quarantine folder, or restores a legitimate message out of quarantine.</summary>
        public FeedbackOutcome ApplyMailboxAction(MessageSnapshot snapshot, TrainingLabel label, bool moveSpam)
        {
            try
            {
                if (label == TrainingLabel.Legitimate)
                {
                    var record = _ctx.Quarantine.List().FirstOrDefault(r => r.MessageKey == snapshot.MessageKey);
                    if (record != null)
                    {
                        var outcome = _quarantine.Restore(record.Id, trainAsLegitimate: false);
                        return outcome == RestoreOutcome.Restored ? FeedbackOutcome.Restored : outcome == RestoreOutcome.Refused ? FeedbackOutcome.Refused : FeedbackOutcome.Failed;
                    }
                    var settings = _ctx.Settings();
                    var quarantineFolder = ResolveQuarantine(snapshot.Locator.StoreId, settings);
                    if (quarantineFolder != null && quarantineFolder.FolderId == snapshot.Locator.FolderId)
                    {
                        var inbox = _ctx.Mailbox.GetDefaultInboxFolder(snapshot.Locator.StoreId);
                        if (inbox == null || inbox.StoreId != snapshot.Locator.StoreId) return FeedbackOutcome.Refused;
                        _ctx.Mailbox.MoveMessage(snapshot.Locator, inbox);
                        return FeedbackOutcome.Restored;
                    }
                    return FeedbackOutcome.Done;
                }

                if (!moveSpam) return FeedbackOutcome.Done;
                var target = ResolveQuarantine(snapshot.Locator.StoreId, _ctx.Settings());
                if (target == null) return FeedbackOutcome.NoQuarantineFolder;
                if (target.StoreId != snapshot.Locator.StoreId) return FeedbackOutcome.Refused;
                if (target.FolderId == snapshot.Locator.FolderId) return FeedbackOutcome.Done;
                var moved = _ctx.Mailbox.MoveMessage(snapshot.Locator, target);
                _ctx.Quarantine.Add(new QuarantineRecord
                {
                    MessageKey = snapshot.MessageKey,
                    StoreId = snapshot.Locator.StoreId,
                    AccountName = snapshot.AccountName,
                    EntryId = moved?.EntryId ?? string.Empty,
                    OriginalFolderId = snapshot.Locator.FolderId,
                    OriginalFolderPath = snapshot.FolderPath,
                    QuarantineFolderId = target.FolderId,
                    Sender = snapshot.Message.From?.ToString() ?? string.Empty,
                    Subject = snapshot.Message.Subject,
                    ReceivedAt = snapshot.ReceivedTime ?? snapshot.Message.Date,
                    Score = 100,
                    Reasons = new[] { new ClassificationReason("USER_MARKED_SPAM", "You marked this message as spam", 0) },
                    QuarantinedAt = DateTimeOffset.UtcNow,
                });
                return FeedbackOutcome.MovedToQuarantine;
            }
            catch (Exception ex)
            {
                _ctx.Log.Write(DiagnosticLevel.Error, "FeedbackActionFailed", Redact.Key(snapshot.MessageKey) + " " + ex.GetType().Name);
                return FeedbackOutcome.Failed;
            }
        }

        private FolderRef ResolveQuarantine(string storeId, FilterSettings settings)
        {
            var configured = settings.GetQuarantineFolder(storeId);
            if (!string.IsNullOrEmpty(configured))
            {
                var folder = _ctx.Mailbox.FindFolder(configured);
                if (folder != null) return folder;
            }
            return _ctx.Mailbox.GetDefaultJunkFolder(storeId);
        }
    }
}
