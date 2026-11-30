using System;
using System.Collections.Generic;

namespace SpamFilter.Core.Training
{
    public enum TrainingLabel
    {
        Legitimate = 0,
        Spam = 1,
    }

    public enum TrainResult
    {
        Trained = 0,
        AlreadyTrained = 1,
        Corrected = 2,
    }

    public readonly struct TokenCounts : IEquatable<TokenCounts>
    {
        public TokenCounts(int spam, int ham)
        {
            Spam = spam;
            Ham = ham;
        }

        public int Spam { get; }

        public int Ham { get; }

        public bool Equals(TokenCounts other) => Spam == other.Spam && Ham == other.Ham;

        public override bool Equals(object obj) => obj is TokenCounts other && Equals(other);

        public override int GetHashCode() => (Spam * 397) ^ Ham;

        public override string ToString() => "spam=" + Spam + " ham=" + Ham;
    }

    public readonly struct CorpusCounts
    {
        public CorpusCounts(int spamMessages, int hamMessages)
        {
            SpamMessages = spamMessages;
            HamMessages = hamMessages;
        }

        public int SpamMessages { get; }

        public int HamMessages { get; }
    }

    /// <summary>
    /// What one trained message contributed. The exact token set is kept so a later correction or removal reverses
    /// precisely the original contribution, even if the tokenizer changes between versions. Tokens are one-way hashes;
    /// no message text is stored.
    /// </summary>
    public sealed class TrainingRecord
    {
        public TrainingRecord(string messageKey, TrainingLabel label, IReadOnlyList<string> tokenHashes, DateTimeOffset trainedAt, string source)
        {
            MessageKey = messageKey ?? throw new ArgumentNullException(nameof(messageKey));
            Label = label;
            TokenHashes = tokenHashes ?? Array.Empty<string>();
            TrainedAt = trainedAt;
            Source = source ?? "manual";
        }

        public string MessageKey { get; }

        public TrainingLabel Label { get; }

        public IReadOnlyList<string> TokenHashes { get; }

        public DateTimeOffset TrainedAt { get; }

        public string Source { get; }
    }

    public interface ITokenStore
    {
        CorpusCounts GetCorpusCounts();

        /// <summary>Returns an entry for every requested hash (zero counts for unknown tokens).</summary>
        IReadOnlyDictionary<string, TokenCounts> GetTokenCounts(IEnumerable<string> tokenHashes);
    }

    public interface ITrainingStore : ITokenStore
    {
        TrainingRecord GetTrainingRecord(string messageKey);

        /// <summary>Atomically removes <paramref name="replaced"/>'s contribution (if any) and adds <paramref name="record"/>'s.</summary>
        void ApplyTraining(TrainingRecord record, TrainingRecord replaced);

        /// <summary>Atomically removes a record and its contribution.</summary>
        void RemoveTraining(TrainingRecord record);

        void Reset();
    }
}
