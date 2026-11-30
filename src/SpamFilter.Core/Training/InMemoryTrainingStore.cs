using System;
using System.Collections.Generic;

namespace SpamFilter.Core.Training
{
    /// <summary>Thread-safe in-process training store (reference implementation; the add-in persists with SQLite).</summary>
    public sealed class InMemoryTrainingStore : ITrainingStore
    {
        private readonly object _gate = new object();
        private readonly Dictionary<string, (int Spam, int Ham)> _tokens = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
        private readonly Dictionary<string, TrainingRecord> _records = new Dictionary<string, TrainingRecord>(StringComparer.Ordinal);
        private int _spamMessages;
        private int _hamMessages;

        public CorpusCounts GetCorpusCounts()
        {
            lock (_gate) return new CorpusCounts(_spamMessages, _hamMessages);
        }

        public IReadOnlyDictionary<string, TokenCounts> GetTokenCounts(IEnumerable<string> tokenHashes)
        {
            var result = new Dictionary<string, TokenCounts>(StringComparer.Ordinal);
            lock (_gate)
            {
                foreach (var hash in tokenHashes)
                {
                    if (result.ContainsKey(hash)) continue;
                    result[hash] = _tokens.TryGetValue(hash, out var c) ? new TokenCounts(c.Spam, c.Ham) : new TokenCounts(0, 0);
                }
            }
            return result;
        }

        public TrainingRecord GetTrainingRecord(string messageKey)
        {
            lock (_gate) return _records.TryGetValue(messageKey, out var r) ? r : null;
        }

        public void ApplyTraining(TrainingRecord record, TrainingRecord replaced)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            lock (_gate)
            {
                if (replaced != null) Contribute(replaced, -1);
                Contribute(record, +1);
                _records[record.MessageKey] = record;
            }
        }

        public void RemoveTraining(TrainingRecord record)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            lock (_gate)
            {
                if (!_records.Remove(record.MessageKey)) return;
                Contribute(record, -1);
            }
        }

        public void Reset()
        {
            lock (_gate)
            {
                _tokens.Clear();
                _records.Clear();
                _spamMessages = 0;
                _hamMessages = 0;
            }
        }

        private void Contribute(TrainingRecord record, int delta)
        {
            var spam = record.Label == TrainingLabel.Spam;
            if (spam) _spamMessages = Math.Max(0, _spamMessages + delta);
            else _hamMessages = Math.Max(0, _hamMessages + delta);
            foreach (var hash in record.TokenHashes)
            {
                _tokens.TryGetValue(hash, out var c);
                c = spam ? (Math.Max(0, c.Spam + delta), c.Ham) : (c.Spam, Math.Max(0, c.Ham + delta));
                if (c.Spam == 0 && c.Ham == 0) _tokens.Remove(hash);
                else _tokens[hash] = c;
            }
        }
    }
}
