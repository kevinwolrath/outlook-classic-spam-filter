using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Diagnostics;

namespace SpamFilter.Core.Processing
{
    public sealed class PipelineContext
    {
        public ClassificationService Classifier { get; set; }

        public IProcessingLedger Ledger { get; set; }

        public IQuarantineLog Quarantine { get; set; }

        public IStatisticsSink Statistics { get; set; }

        public Func<FilterSettings> Settings { get; set; }

        public IMailboxActions Mailbox { get; set; }

        public IMailboxDispatcher Dispatcher { get; set; }

        public IDiagnosticLog Log { get; set; } = NullDiagnosticLog.Instance;

        public IPipelineObserver Observer { get; set; }

        internal void Validate()
        {
            if (Classifier == null) throw new ArgumentException("Classifier is required.");
            if (Ledger == null) throw new ArgumentException("Ledger is required.");
            if (Quarantine == null) throw new ArgumentException("Quarantine log is required.");
            if (Statistics == null) throw new ArgumentException("Statistics sink is required.");
            if (Settings == null) throw new ArgumentException("Settings provider is required.");
            if (Mailbox == null) throw new ArgumentException("Mailbox actions are required.");
            if (Dispatcher == null) throw new ArgumentException("Mailbox dispatcher is required.");
            if (Log == null) Log = NullDiagnosticLog.Instance;
        }
    }

    /// <summary>
    /// Message lifecycle: deduplicated intake (any thread) → classification on a background worker → mailbox actions
    /// marshalled back to the mailbox thread. Failures never move or delete a message; they are recorded and retried by
    /// reconciliation up to <see cref="FilterSettings.MaxProcessingAttempts"/> times.
    /// </summary>
    public sealed class ProcessingPipeline : IDisposable
    {
        private readonly PipelineContext _ctx;
        private readonly object _gate = new object();
        private readonly HashSet<string> _inFlight = new HashSet<string>(StringComparer.Ordinal);
        private readonly Queue<MessageSnapshot> _queue = new Queue<MessageSnapshot>();
        private readonly SemaphoreSlim _signal = new SemaphoreSlim(0);
        private readonly CancellationTokenSource _shutdown = new CancellationTokenSource();
        private readonly Task _worker;
        private TaskCompletionSource<bool> _idle = NewCompletedIdle();
        private int _pending;
        private bool _disposed;

        public ProcessingPipeline(PipelineContext context)
        {
            _ctx = context ?? throw new ArgumentNullException(nameof(context));
            _ctx.Validate();
            _worker = Task.Factory.StartNew(WorkerLoop, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
        }

        public int PendingCount
        {
            get
            {
                lock (_gate) return _pending;
            }
        }

        public bool IsInFlight(string messageKey)
        {
            lock (_gate) return _inFlight.Contains(messageKey);
        }

        /// <summary>Accepts a message for processing. Safe to call from any thread; never blocks on classification.</summary>
        public EnqueueResult Enqueue(MessageSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            var settings = _ctx.Settings();
            if (!settings.AutoFilteringEnabled || !settings.IsStoreEnabled(snapshot.Locator.StoreId)) return EnqueueResult.Disabled;
            lock (_gate)
            {
                if (_disposed || _shutdown.IsCancellationRequested) return EnqueueResult.ShuttingDown;
                if (_inFlight.Contains(snapshot.MessageKey)) return EnqueueResult.Duplicate;
                var entry = SafeGetLedger(snapshot.MessageKey);
                if (entry != null)
                {
                    if (entry.State == ProcessingState.Completed || entry.State == ProcessingState.UserOverride) return EnqueueResult.Skipped;
                    if (entry.State == ProcessingState.Failed && entry.Attempts >= settings.MaxProcessingAttempts) return EnqueueResult.Skipped;
                }
                _inFlight.Add(snapshot.MessageKey);
                _queue.Enqueue(snapshot);
                if (_pending++ == 0) _idle = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            _signal.Release();
            return EnqueueResult.Accepted;
        }

        /// <summary>Completes when every accepted message has been fully processed (including mailbox actions).</summary>
        public async Task<bool> WhenIdleAsync(TimeSpan timeout)
        {
            Task idle;
            lock (_gate) idle = _idle.Task;
            var finished = await Task.WhenAny(idle, Task.Delay(timeout)).ConfigureAwait(false);
            return finished == idle;
        }

        private LedgerEntry SafeGetLedger(string key)
        {
            try
            {
                return _ctx.Ledger.Get(key);
            }
            catch (Exception ex)
            {
                _ctx.Log.Write(DiagnosticLevel.Error, "LedgerReadFailed", ex.GetType().Name);
                return null;
            }
        }

        private async Task WorkerLoop()
        {
            var token = _shutdown.Token;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await _signal.WaitAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                MessageSnapshot snapshot;
                lock (_gate)
                {
                    if (_queue.Count == 0) continue;
                    snapshot = _queue.Dequeue();
                }
                ProcessOnWorker(snapshot);
            }
        }

        private void ProcessOnWorker(MessageSnapshot snapshot)
        {
            ClassificationResult result;
            try
            {
                result = _ctx.Classifier.Classify(snapshot.Message);
                _ctx.Observer?.OnClassified(snapshot, result, Environment.CurrentManagedThreadId);
            }
            catch (Exception ex)
            {
                Fail(snapshot, null, "classify", ex);
                Finish(snapshot.MessageKey);
                return;
            }

            _ctx.Log.Write(DiagnosticLevel.Debug, "Classified", Redact.Key(snapshot.MessageKey) + " " + result.Summary + " " + string.Join(",", result.ReasonCodes) + " " + result.Elapsed.TotalMilliseconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "ms");

            var settings = _ctx.Settings();
            var needsMailbox = !settings.AuditOnly && (result.Verdict == Verdict.Spam || (result.Verdict == Verdict.Suspicious && settings.FlagSuspicious));
            if (!needsMailbox)
            {
                try
                {
                    var action = settings.AuditOnly && result.Verdict != Verdict.Legitimate ? ProcessingAction.AuditOnly : ProcessingAction.None;
                    Complete(snapshot, result, action, settings.AuditOnly, null);
                }
                catch (Exception ex)
                {
                    Fail(snapshot, result, "record", ex);
                }
                Finish(snapshot.MessageKey);
                return;
            }

            try
            {
                _ctx.Dispatcher.Post(() =>
                {
                    try
                    {
                        ExecuteOnMailboxThread(snapshot, result);
                    }
                    catch (Exception ex)
                    {
                        Fail(snapshot, result, "mailbox", ex);
                    }
                    finally
                    {
                        Finish(snapshot.MessageKey);
                    }
                });
            }
            catch (Exception ex)
            {
                Fail(snapshot, result, "dispatch", ex);
                Finish(snapshot.MessageKey);
            }
        }

        private void ExecuteOnMailboxThread(MessageSnapshot snapshot, ClassificationResult result)
        {
            var settings = _ctx.Settings();
            var current = SafeGetLedger(snapshot.MessageKey);
            if (current != null && current.State == ProcessingState.UserOverride)
            {
                // The user acted on this message while it was being classified; the stale result is discarded.
                _ctx.Log.Write(DiagnosticLevel.Info, "StaleResultDiscarded", Redact.Key(snapshot.MessageKey));
                return;
            }
            if (settings.AuditOnly)
            {
                Complete(snapshot, result, result.Verdict == Verdict.Legitimate ? ProcessingAction.None : ProcessingAction.AuditOnly, true, null);
                return;
            }

            if (result.Verdict == Verdict.Suspicious)
            {
                _ctx.Mailbox.FlagForReview(snapshot.Locator, result);
                _ctx.Observer?.OnActionExecuted(snapshot, ProcessingAction.Flagged, Environment.CurrentManagedThreadId);
                Complete(snapshot, result, ProcessingAction.Flagged, false, null);
                return;
            }

            var target = ResolveQuarantineFolder(snapshot.Locator.StoreId, settings);
            if (target == null)
            {
                var attempts = _ctx.Ledger.RecordFailure(snapshot.MessageKey, result.Verdict, result.Score, "NoQuarantineFolder");
                _ctx.Log.Write(DiagnosticLevel.Error, "NoQuarantineFolder", Redact.Key(snapshot.MessageKey) + " attempt " + attempts);
                _ctx.Observer?.OnFailed(snapshot, "resolve-folder", new InvalidOperationException("No quarantine folder is available for this account."));
                return;
            }
            if (!string.Equals(target.StoreId, snapshot.Locator.StoreId, StringComparison.Ordinal))
            {
                // REQ-18: never move a message into a different account.
                _ctx.Log.Write(DiagnosticLevel.Error, "CrossAccountMoveRefused", Redact.Key(snapshot.MessageKey));
                Complete(snapshot, result, ProcessingAction.NotMoved, false, "QuarantineFolderInOtherAccount");
                return;
            }
            if (string.Equals(target.FolderId, snapshot.Locator.FolderId, StringComparison.Ordinal))
            {
                Complete(snapshot, result, ProcessingAction.None, false, "AlreadyInQuarantine");
                return;
            }

            MessageLocator moved;
            try
            {
                moved = _ctx.Mailbox.MoveMessage(snapshot.Locator, target);
            }
            catch (Exception ex)
            {
                Fail(snapshot, result, "move", ex);
                return;
            }
            _ctx.Observer?.OnActionExecuted(snapshot, ProcessingAction.Quarantined, Environment.CurrentManagedThreadId);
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
                Score = result.Score,
                Reasons = result.Reasons.Where(r => r.Points != 0 || r.Code.StartsWith("SENDER_", StringComparison.Ordinal)).ToList(),
                QuarantinedAt = DateTimeOffset.UtcNow,
            });
            Complete(snapshot, result, ProcessingAction.Quarantined, false, null);
            _ctx.Log.Write(DiagnosticLevel.Info, "Quarantined", Redact.Key(snapshot.MessageKey) + " score " + result.Score.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
        }

        internal FolderRef ResolveQuarantineFolder(string storeId, FilterSettings settings)
        {
            var configured = settings.GetQuarantineFolder(storeId);
            if (!string.IsNullOrEmpty(configured))
            {
                var folder = _ctx.Mailbox.FindFolder(configured);
                if (folder != null) return folder;
                _ctx.Log.Write(DiagnosticLevel.Error, "ConfiguredQuarantineFolderMissing", Redact.Key(storeId));
            }
            return _ctx.Mailbox.GetDefaultJunkFolder(storeId);
        }

        private void Complete(MessageSnapshot snapshot, ClassificationResult result, ProcessingAction action, bool auditOnly, string note)
        {
            _ctx.Ledger.RecordCompleted(snapshot.MessageKey, result.Verdict, result.Score, action, note);
            _ctx.Statistics.RecordClassification(new ClassificationLogEntry
            {
                LoggedAt = DateTimeOffset.UtcNow,
                Verdict = result.Verdict,
                Score = result.Score,
                ElapsedMilliseconds = result.Elapsed.TotalMilliseconds,
                Action = action,
                AuditOnly = auditOnly,
                ReasonCodes = result.Reasons.Where(r => r.Points > 0 || r.Code == "SENDER_BLOCKLISTED").Select(r => r.Code).Distinct().ToList(),
            });
        }

        private void Fail(MessageSnapshot snapshot, ClassificationResult result, string stage, Exception error)
        {
            try
            {
                var attempts = _ctx.Ledger.RecordFailure(snapshot.MessageKey, result?.Verdict, result?.Score, stage + ":" + error.GetType().Name);
                _ctx.Log.Write(DiagnosticLevel.Error, "ProcessingFailed", Redact.Key(snapshot.MessageKey) + " stage " + stage + " " + error.GetType().Name + " attempt " + attempts);
            }
            catch (Exception ledgerError)
            {
                _ctx.Log.Write(DiagnosticLevel.Error, "LedgerWriteFailed", ledgerError.GetType().Name);
            }
            try
            {
                _ctx.Observer?.OnFailed(snapshot, stage, error);
            }
            catch (Exception)
            {
                // Observers must not break processing.
            }
        }

        private void Finish(string messageKey)
        {
            TaskCompletionSource<bool> idle = null;
            lock (_gate)
            {
                _inFlight.Remove(messageKey);
                if (_pending > 0 && --_pending == 0) idle = _idle;
            }
            idle?.TrySetResult(true);
        }

        private static TaskCompletionSource<bool> NewCompletedIdle()
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            tcs.SetResult(true);
            return tcs;
        }

        /// <summary>Stops intake and the worker. Messages not yet processed stay untouched and are found by the next scan.</summary>
        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
            }
            _shutdown.Cancel();
            try
            {
                _worker.Wait(TimeSpan.FromSeconds(5));
            }
            catch (AggregateException)
            {
            }
            TaskCompletionSource<bool> idle;
            lock (_gate)
            {
                _queue.Clear();
                _inFlight.Clear();
                _pending = 0;
                idle = _idle;
            }
            idle.TrySetResult(false);
            _shutdown.Dispose();
            _signal.Dispose();
        }
    }
}
