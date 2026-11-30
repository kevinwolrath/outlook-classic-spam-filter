using System;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Diagnostics;
using SpamFilter.Core.Training;

namespace SpamFilter.Core.Processing
{
    /// <summary>Restores quarantined messages. Must be called on the mailbox thread.</summary>
    public sealed class QuarantineService
    {
        private readonly PipelineContext _ctx;
        private readonly Trainer _trainer;

        public QuarantineService(PipelineContext context, Trainer trainer)
        {
            _ctx = context ?? throw new ArgumentNullException(nameof(context));
            _trainer = trainer ?? throw new ArgumentNullException(nameof(trainer));
        }

        public RestoreOutcome Restore(long recordId, bool trainAsLegitimate)
        {
            var record = _ctx.Quarantine.Get(recordId);
            if (record == null) return RestoreOutcome.NotFound;
            if (record.RestoredAt.HasValue) return RestoreOutcome.AlreadyRestored;

            var target = _ctx.Mailbox.FindFolder(record.OriginalFolderId) ?? _ctx.Mailbox.GetDefaultInboxFolder(record.StoreId);
            if (target == null) return RestoreOutcome.Failed;
            if (!string.Equals(target.StoreId, record.StoreId, StringComparison.Ordinal))
            {
                _ctx.Log.Write(DiagnosticLevel.Error, "CrossAccountRestoreRefused", Redact.Key(record.MessageKey));
                return RestoreOutcome.Refused;
            }

            var previous = _ctx.Ledger.Get(record.MessageKey);
            // Mark the user's decision first so the "item added" event raised by the move back is ignored.
            _ctx.Ledger.SetUserOverride(record.MessageKey, TrainingLabel.Legitimate);
            MessageLocator restored;
            try
            {
                restored = _ctx.Mailbox.MoveMessage(new MessageLocator(record.StoreId, record.QuarantineFolderId, record.EntryId), target);
            }
            catch (Exception ex)
            {
                _ctx.Log.Write(DiagnosticLevel.Error, "RestoreFailed", Redact.Key(record.MessageKey) + " " + ex.GetType().Name);
                return RestoreOutcome.Failed;
            }
            _ctx.Quarantine.MarkRestored(recordId, DateTimeOffset.UtcNow, restored?.EntryId);
            _ctx.Statistics.RecordCorrection(record.MessageKey, previous?.Verdict ?? Verdict.Spam, TrainingLabel.Legitimate);
            if (trainAsLegitimate && restored != null)
            {
                var message = _ctx.Mailbox.LoadMessage(restored);
                if (message != null) _trainer.Train(message, record.MessageKey, TrainingLabel.Legitimate, "restore");
            }
            _ctx.Log.Write(DiagnosticLevel.Info, "Restored", Redact.Key(record.MessageKey));
            return RestoreOutcome.Restored;
        }
    }
}
