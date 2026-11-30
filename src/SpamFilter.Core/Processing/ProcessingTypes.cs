using System;
using System.Collections.Generic;
using System.Linq;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Model;
using SpamFilter.Core.Training;

namespace SpamFilter.Core.Processing
{
    public enum EnqueueResult
    {
        Accepted = 0,
        Duplicate = 1,
        Skipped = 2,
        Disabled = 3,
        ShuttingDown = 4,
    }

    public enum ProcessingState
    {
        Completed = 0,
        Failed = 1,
        UserOverride = 2,
    }

    public enum ProcessingAction
    {
        None = 0,
        Flagged = 1,
        Quarantined = 2,
        AuditOnly = 3,
        NotMoved = 4,
    }

    public enum RestoreOutcome
    {
        Restored = 0,
        NotFound = 1,
        AlreadyRestored = 2,
        Refused = 3,
        Failed = 4,
    }

    /// <summary>A folder in a specific Outlook store (account). Ids are Outlook EntryIDs/StoreIDs.</summary>
    public sealed class FolderRef
    {
        public FolderRef(string storeId, string folderId, string path)
        {
            StoreId = storeId ?? string.Empty;
            FolderId = folderId ?? string.Empty;
            Path = path ?? string.Empty;
        }

        public string StoreId { get; }

        public string FolderId { get; }

        public string Path { get; }

        public override string ToString() => Path.Length > 0 ? Path : FolderId;
    }

    /// <summary>Where a message currently lives. EntryId changes when IMAP messages move.</summary>
    public sealed class MessageLocator
    {
        public MessageLocator(string storeId, string folderId, string entryId)
        {
            StoreId = storeId ?? string.Empty;
            FolderId = folderId ?? string.Empty;
            EntryId = entryId ?? string.Empty;
        }

        public string StoreId { get; }

        public string FolderId { get; }

        public string EntryId { get; }
    }

    /// <summary>Immutable data extracted on the Outlook thread and handed to background classification.</summary>
    public sealed class MessageSnapshot
    {
        public MessageSnapshot(string messageKey, MessageLocator locator, string accountName, string folderPath, DateTimeOffset? receivedTime, EmailMessage message)
        {
            MessageKey = messageKey ?? throw new ArgumentNullException(nameof(messageKey));
            Locator = locator ?? throw new ArgumentNullException(nameof(locator));
            AccountName = accountName ?? string.Empty;
            FolderPath = folderPath ?? string.Empty;
            ReceivedTime = receivedTime;
            Message = message ?? throw new ArgumentNullException(nameof(message));
        }

        public string MessageKey { get; }

        public MessageLocator Locator { get; }

        public string AccountName { get; }

        public string FolderPath { get; }

        public DateTimeOffset? ReceivedTime { get; }

        public EmailMessage Message { get; }
    }

    public sealed class LedgerEntry
    {
        public string MessageKey { get; set; }

        public ProcessingState State { get; set; }

        public Verdict? Verdict { get; set; }

        public double? Score { get; set; }

        public ProcessingAction Action { get; set; }

        public int Attempts { get; set; }

        public string LastError { get; set; }

        public DateTimeOffset UpdatedAt { get; set; }
    }

    /// <summary>Durable record of which messages were processed (deduplication across events, scans and restarts).</summary>
    public interface IProcessingLedger
    {
        LedgerEntry Get(string messageKey);

        void RecordCompleted(string messageKey, Verdict verdict, double score, ProcessingAction action, string note);

        /// <summary>Records a failed attempt and returns the new attempt count.</summary>
        int RecordFailure(string messageKey, Verdict? verdict, double? score, string error);

        /// <summary>The user decided about this message; automatic processing must never act on it again.</summary>
        void SetUserOverride(string messageKey, TrainingLabel label);
    }

    public sealed class QuarantineRecord
    {
        public long Id { get; set; }

        public string MessageKey { get; set; }

        public string StoreId { get; set; }

        public string AccountName { get; set; }

        /// <summary>Current EntryID of the message inside the quarantine folder.</summary>
        public string EntryId { get; set; }

        public string OriginalFolderId { get; set; }

        public string OriginalFolderPath { get; set; }

        public string QuarantineFolderId { get; set; }

        public string Sender { get; set; }

        public string Subject { get; set; }

        public DateTimeOffset? ReceivedAt { get; set; }

        public double Score { get; set; }

        public IReadOnlyList<ClassificationReason> Reasons { get; set; } = Array.Empty<ClassificationReason>();

        public IReadOnlyList<string> ReasonCodes => Reasons.Select(r => r.Code).ToList();

        public DateTimeOffset QuarantinedAt { get; set; }

        public DateTimeOffset? RestoredAt { get; set; }
    }

    public interface IQuarantineLog
    {
        long Add(QuarantineRecord record);

        QuarantineRecord Get(long id);

        IReadOnlyList<QuarantineRecord> List(bool includeRestored = false);

        void MarkRestored(long id, DateTimeOffset restoredAt, string restoredEntryId);
    }

    public sealed class ClassificationLogEntry
    {
        public DateTimeOffset LoggedAt { get; set; }

        public Verdict Verdict { get; set; }

        public double Score { get; set; }

        public double ElapsedMilliseconds { get; set; }

        public ProcessingAction Action { get; set; }

        public bool AuditOnly { get; set; }

        public IReadOnlyList<string> ReasonCodes { get; set; } = Array.Empty<string>();
    }

    public interface IStatisticsSink
    {
        void RecordClassification(ClassificationLogEntry entry);

        /// <summary>The user corrected a decision (false positive when <paramref name="toLabel"/> is legitimate).</summary>
        void RecordCorrection(string messageKey, Verdict? previousVerdict, TrainingLabel toLabel);
    }

    /// <summary>
    /// Operations on the real mailbox. Implementations wrap the Outlook Object Model and must only be called on the
    /// Outlook (mailbox) thread; the pipeline guarantees this through <see cref="IMailboxDispatcher"/>.
    /// </summary>
    public interface IMailboxActions
    {
        FolderRef FindFolder(string folderId);

        FolderRef GetDefaultJunkFolder(string storeId);

        FolderRef GetDefaultInboxFolder(string storeId);

        /// <summary>Moves a message (never copies or deletes) and returns its new location. Throws on failure.</summary>
        MessageLocator MoveMessage(MessageLocator message, FolderRef target);

        void FlagForReview(MessageLocator message, ClassificationResult result);

        /// <summary>Re-reads a message for training; returns null when it no longer exists.</summary>
        EmailMessage LoadMessage(MessageLocator message);
    }

    /// <summary>Marshals work onto the mailbox (Outlook UI) thread.</summary>
    public interface IMailboxDispatcher
    {
        void Post(Action action);
    }

    public interface IPipelineObserver
    {
        void OnClassified(MessageSnapshot snapshot, ClassificationResult result, int threadId);

        void OnActionExecuted(MessageSnapshot snapshot, ProcessingAction action, int threadId);

        void OnFailed(MessageSnapshot snapshot, string stage, Exception error);
    }

    public interface IDiagnosticLog
    {
        void Write(DiagnosticLevel level, string eventName, string detail);
    }

    public sealed class NullDiagnosticLog : IDiagnosticLog
    {
        public static readonly NullDiagnosticLog Instance = new NullDiagnosticLog();

        public void Write(DiagnosticLevel level, string eventName, string detail)
        {
        }
    }
}
