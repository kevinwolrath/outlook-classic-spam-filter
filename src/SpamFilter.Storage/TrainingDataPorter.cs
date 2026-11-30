using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using SpamFilter.Core.Training;

namespace SpamFilter.Storage
{
    public enum ImportMode
    {
        /// <summary>Add imported records; records already trained with another label are corrected.</summary>
        Merge = 0,

        /// <summary>Reset all training data first, then import.</summary>
        Replace = 1,
    }

    public sealed class ImportSummary
    {
        public int Imported { get; internal set; }

        public int Corrected { get; internal set; }

        public int Skipped { get; internal set; }
    }

    /// <summary>Import, export and reset of training data. The export contains token hashes only, no message text.</summary>
    public sealed class TrainingDataPorter
    {
        public const string Format = "spamfilter-training";
        public const int FormatVersion = 1;

        private readonly SqliteTrainingStore _store;

        public TrainingDataPorter(SqliteTrainingStore store)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
        }

        [DataContract]
        private sealed class ExportDocument
        {
            [DataMember(Name = "format", Order = 1)] public string Format { get; set; }
            [DataMember(Name = "version", Order = 2)] public int Version { get; set; }
            [DataMember(Name = "exportedAt", Order = 3)] public string ExportedAt { get; set; }
            [DataMember(Name = "records", Order = 4)] public List<ExportRecord> Records { get; set; }
        }

        [DataContract]
        private sealed class ExportRecord
        {
            [DataMember(Name = "key", Order = 1)] public string Key { get; set; }
            [DataMember(Name = "label", Order = 2)] public string Label { get; set; }
            [DataMember(Name = "tokens", Order = 3)] public string Tokens { get; set; }
            [DataMember(Name = "trainedAt", Order = 4)] public string TrainedAt { get; set; }
            [DataMember(Name = "source", Order = 5)] public string Source { get; set; }
        }

        public int Export(Stream destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            var records = _store.ListTrainingRecords();
            var doc = new ExportDocument
            {
                Format = Format,
                Version = FormatVersion,
                ExportedAt = DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                Records = records.Select(r => new ExportRecord
                {
                    Key = r.MessageKey,
                    Label = r.Label == TrainingLabel.Spam ? "spam" : "legitimate",
                    Tokens = string.Join(" ", r.TokenHashes),
                    TrainedAt = r.TrainedAt.ToString("o", CultureInfo.InvariantCulture),
                    Source = r.Source,
                }).ToList(),
            };
            new DataContractJsonSerializer(typeof(ExportDocument)).WriteObject(destination, doc);
            return records.Count;
        }

        public ImportSummary Import(Stream source, ImportMode mode)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            ExportDocument doc;
            try
            {
                doc = (ExportDocument)new DataContractJsonSerializer(typeof(ExportDocument)).ReadObject(source);
            }
            catch (SerializationException ex)
            {
                throw new InvalidDataException("The file is not a valid spam filter training export.", ex);
            }
            if (doc == null || doc.Format != Format || doc.Version > FormatVersion || doc.Records == null)
            {
                throw new InvalidDataException("The file is not a supported spam filter training export.");
            }
            var parsed = new List<TrainingRecord>();
            foreach (var r in doc.Records)
            {
                if (string.IsNullOrWhiteSpace(r.Key) || (r.Label != "spam" && r.Label != "legitimate")) throw new InvalidDataException("The training export contains an invalid record.");
                var tokens = (r.Tokens ?? string.Empty).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Any(t => t.Length > 64)) throw new InvalidDataException("The training export contains an invalid token.");
                var at = DateTimeOffset.TryParse(r.TrainedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t : DateTimeOffset.UtcNow;
                parsed.Add(new TrainingRecord(r.Key, r.Label == "spam" ? TrainingLabel.Spam : TrainingLabel.Legitimate, tokens, at, string.IsNullOrEmpty(r.Source) ? "import" : r.Source));
            }
            if (mode == ImportMode.Replace) _store.Reset();
            var summary = new ImportSummary();
            foreach (var record in parsed)
            {
                var existing = _store.GetTrainingRecord(record.MessageKey);
                if (existing != null && existing.Label == record.Label)
                {
                    summary.Skipped++;
                    continue;
                }
                _store.ApplyTraining(record, existing);
                if (existing == null) summary.Imported++;
                else summary.Corrected++;
            }
            return summary;
        }

        public void Reset() => _store.Reset();
    }
}
