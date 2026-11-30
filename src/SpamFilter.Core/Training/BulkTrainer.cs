using System;
using System.Collections.Generic;
using System.Threading;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Model;

namespace SpamFilter.Core.Training
{
    public sealed class BulkTrainingItem
    {
        public BulkTrainingItem(EmailMessage message, string messageKey)
        {
            Message = message ?? throw new ArgumentNullException(nameof(message));
            MessageKey = messageKey ?? throw new ArgumentNullException(nameof(messageKey));
        }

        public EmailMessage Message { get; }

        public string MessageKey { get; }
    }

    public sealed class BulkTrainingOptions
    {
        /// <summary>The label for every selected message. Must be chosen explicitly; there is no default.</summary>
        public TrainingLabel? Label { get; set; }

        /// <summary>Leave out messages that currently look suspicious or spam when training as legitimate (on by default),
        /// so an inbox is never blindly assumed to be clean.</summary>
        public bool ExcludeSuspiciousFromLegitimate { get; set; } = true;

        public int? MaxMessages { get; set; }

        public string Source { get; set; } = "bulk";
    }

    public sealed class BulkTrainingProgress
    {
        public BulkTrainingProgress(int processed, int trained)
        {
            Processed = processed;
            Trained = trained;
        }

        public int Processed { get; }

        public int Trained { get; }
    }

    public sealed class BulkTrainingSummary
    {
        public int Processed { get; internal set; }

        public int Trained { get; internal set; }

        public int Corrected { get; internal set; }

        public int AlreadyTrained { get; internal set; }

        public int ExcludedForReview { get; internal set; }

        public int Failed { get; internal set; }

        public bool Cancelled { get; internal set; }

        public List<string> ExcludedMessageKeys { get; } = new List<string>();

        public void Add(BulkTrainingSummary other)
        {
            if (other == null) return;
            Processed += other.Processed;
            Trained += other.Trained;
            Corrected += other.Corrected;
            AlreadyTrained += other.AlreadyTrained;
            ExcludedForReview += other.ExcludedForReview;
            Failed += other.Failed;
            Cancelled |= other.Cancelled;
            ExcludedMessageKeys.AddRange(other.ExcludedMessageKeys);
        }

        public override string ToString() =>
            $"processed {Processed}, trained {Trained}, corrected {Corrected}, already trained {AlreadyTrained}, excluded for review {ExcludedForReview}, failed {Failed}" + (Cancelled ? " (cancelled)" : string.Empty);
    }

    /// <summary>Supervised bulk training from existing folders (e.g. Inbox as legitimate, Junk as spam).</summary>
    public sealed class BulkTrainer
    {
        private readonly Trainer _trainer;
        private readonly ClassificationService _classifier;

        public BulkTrainer(Trainer trainer, ClassificationService classifier)
        {
            _trainer = trainer ?? throw new ArgumentNullException(nameof(trainer));
            _classifier = classifier ?? throw new ArgumentNullException(nameof(classifier));
        }

        public BulkTrainingSummary Train(IEnumerable<BulkTrainingItem> items, BulkTrainingOptions options, CancellationToken cancellationToken = default, IProgress<BulkTrainingProgress> progress = null)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (!options.Label.HasValue) throw new ArgumentException("Bulk training requires an explicitly chosen label (spam or legitimate).", nameof(options));
            var label = options.Label.Value;
            var summary = new BulkTrainingSummary();
            foreach (var item in items)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    summary.Cancelled = true;
                    break;
                }
                if (options.MaxMessages.HasValue && summary.Processed >= options.MaxMessages.Value) break;
                summary.Processed++;
                try
                {
                    var existing = _trainer.Store.GetTrainingRecord(item.MessageKey);
                    if (existing != null && existing.Label == label)
                    {
                        summary.AlreadyTrained++;
                        continue;
                    }
                    if (label == TrainingLabel.Legitimate && options.ExcludeSuspiciousFromLegitimate && existing == null)
                    {
                        var result = _classifier.Classify(item.Message);
                        if (result.Verdict != Verdict.Legitimate)
                        {
                            summary.ExcludedForReview++;
                            summary.ExcludedMessageKeys.Add(item.MessageKey);
                            continue;
                        }
                    }
                    switch (_trainer.Train(item.Message, item.MessageKey, label, options.Source))
                    {
                        case TrainResult.Trained:
                            summary.Trained++;
                            break;
                        case TrainResult.Corrected:
                            summary.Corrected++;
                            break;
                        default:
                            summary.AlreadyTrained++;
                            break;
                    }
                }
                catch (Exception)
                {
                    summary.Failed++;
                }
                progress?.Report(new BulkTrainingProgress(summary.Processed, summary.Trained + summary.Corrected));
            }
            return summary;
        }
    }
}
