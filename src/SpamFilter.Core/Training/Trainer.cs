using System;
using System.Linq;
using SpamFilter.Core.Model;

namespace SpamFilter.Core.Training
{
    /// <summary>Incremental supervised training with duplicate prevention and exact correction.</summary>
    public sealed class Trainer
    {
        private readonly ITrainingStore _store;
        private readonly object _gate = new object();

        public Trainer(ITrainingStore store)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
        }

        public ITrainingStore Store => _store;

        public TrainResult Train(EmailMessage message, string messageKey, TrainingLabel label, string source = "manual")
        {
            if (message == null) throw new ArgumentNullException(nameof(message));
            if (string.IsNullOrEmpty(messageKey)) throw new ArgumentException("A message key is required.", nameof(messageKey));
            var hashes = Tokenizer.HashedTokens(message).ToArray();
            lock (_gate)
            {
                var existing = _store.GetTrainingRecord(messageKey);
                if (existing != null && existing.Label == label) return TrainResult.AlreadyTrained;
                var record = new TrainingRecord(messageKey, label, hashes, DateTimeOffset.UtcNow, source);
                _store.ApplyTraining(record, existing);
                return existing == null ? TrainResult.Trained : TrainResult.Corrected;
            }
        }

        /// <summary>Removes a message's training contribution. Returns false when it was never trained.</summary>
        public bool Untrain(string messageKey)
        {
            lock (_gate)
            {
                var existing = _store.GetTrainingRecord(messageKey);
                if (existing == null) return false;
                _store.RemoveTraining(existing);
                return true;
            }
        }
    }
}
