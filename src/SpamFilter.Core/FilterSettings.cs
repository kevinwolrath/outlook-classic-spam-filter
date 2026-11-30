using System;
using System.Collections.Generic;
using System.Linq;

namespace SpamFilter.Core
{
    public enum DiagnosticLevel
    {
        Off = 0,
        Error = 1,
        Info = 2,
        Debug = 3,
    }

    /// <summary>All user-configurable behaviour. Persisted by SpamFilter.Storage.SettingsRepository.</summary>
    public sealed class FilterSettings
    {
        public const double DefaultSuspiciousThreshold = 50;
        public const double DefaultSpamThreshold = 85;

        /// <summary>Master switch for automatic processing of new messages.</summary>
        public bool AutoFilteringEnabled { get; set; } = true;

        /// <summary>Record decisions but never move or flag messages. Default until quarantine is explicitly enabled.</summary>
        public bool AuditOnly { get; set; } = true;

        public double SuspiciousThreshold { get; set; } = DefaultSuspiciousThreshold;

        public double SpamThreshold { get; set; } = DefaultSpamThreshold;

        /// <summary>Mark suspicious messages (category) for review when not in audit mode.</summary>
        public bool FlagSuspicious { get; set; } = true;

        /// <summary>Number of trained messages per class at which the Bayesian component reaches full weight.</summary>
        public int MinTrainingPerClass { get; set; } = 10;

        /// <summary>authserv-id values of the user's own receiving mail servers whose Authentication-Results are trusted.
        /// When empty, only results from the server named in the topmost Received header are trusted.</summary>
        public List<string> TrustedAuthServIds { get; set; } = new List<string>();

        /// <summary>Additional user-defined spam phrases (case-insensitive).</summary>
        public List<string> CustomSpamPhrases { get; set; } = new List<string>();

        public int MaxProcessingAttempts { get; set; } = 3;

        public int ReconciliationIntervalMinutes { get; set; } = 5;

        public int ReconciliationLookbackHours { get; set; } = 72;

        public int ReconciliationBatchSize { get; set; } = 200;

        /// <summary>When bulk-training a folder as legitimate, leave out messages the filter currently rates suspicious or spam.</summary>
        public bool ExcludeSuspiciousFromLegitimateTraining { get; set; } = true;

        public DiagnosticLevel DiagnosticLevel { get; set; } = DiagnosticLevel.Error;

        /// <summary>Store ids (Outlook StoreID) for which automatic filtering is switched off.</summary>
        public List<string> DisabledStores { get; set; } = new List<string>();

        /// <summary>Quarantine folder (folder entry id) per store id. Missing entries use the store's junk folder.</summary>
        public Dictionary<string, string> QuarantineFolders { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        public static FilterSettings CreateDefault() => new FilterSettings();

        public string GetQuarantineFolder(string storeId)
        {
            if (storeId == null) return null;
            return QuarantineFolders.TryGetValue(storeId, out var folder) && !string.IsNullOrEmpty(folder) ? folder : null;
        }

        public void SetQuarantineFolder(string storeId, string folderId)
        {
            if (storeId == null) throw new ArgumentNullException(nameof(storeId));
            if (string.IsNullOrEmpty(folderId))
            {
                QuarantineFolders.Remove(storeId);
            }
            else
            {
                QuarantineFolders[storeId] = folderId;
            }
        }

        public bool IsStoreEnabled(string storeId) => storeId == null || !DisabledStores.Contains(storeId, StringComparer.Ordinal);

        /// <summary>Validates and normalises values coming from the UI or from storage.</summary>
        public void Normalize()
        {
            SuspiciousThreshold = Clamp(SuspiciousThreshold, 1, 99);
            SpamThreshold = Clamp(SpamThreshold, 1, 100);
            if (SpamThreshold <= SuspiciousThreshold)
            {
                SpamThreshold = Math.Min(100, SuspiciousThreshold + 1);
            }
            MinTrainingPerClass = Math.Max(1, MinTrainingPerClass);
            MaxProcessingAttempts = Math.Max(1, MaxProcessingAttempts);
            ReconciliationIntervalMinutes = Math.Max(1, ReconciliationIntervalMinutes);
            ReconciliationLookbackHours = Math.Max(1, ReconciliationLookbackHours);
            ReconciliationBatchSize = Math.Max(1, ReconciliationBatchSize);
            TrustedAuthServIds = (TrustedAuthServIds ?? new List<string>()).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim().ToLowerInvariant()).Distinct().ToList();
            CustomSpamPhrases = (CustomSpamPhrases ?? new List<string>()).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            DisabledStores = (DisabledStores ?? new List<string>()).Where(s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.Ordinal).ToList();
            QuarantineFolders = QuarantineFolders ?? new Dictionary<string, string>(StringComparer.Ordinal);
        }

        private static double Clamp(double value, double min, double max) =>
            double.IsNaN(value) ? min : Math.Max(min, Math.Min(max, value));

        public FilterSettings Clone() => new FilterSettings
        {
            AutoFilteringEnabled = AutoFilteringEnabled,
            AuditOnly = AuditOnly,
            SuspiciousThreshold = SuspiciousThreshold,
            SpamThreshold = SpamThreshold,
            FlagSuspicious = FlagSuspicious,
            MinTrainingPerClass = MinTrainingPerClass,
            TrustedAuthServIds = new List<string>(TrustedAuthServIds ?? new List<string>()),
            CustomSpamPhrases = new List<string>(CustomSpamPhrases ?? new List<string>()),
            MaxProcessingAttempts = MaxProcessingAttempts,
            ReconciliationIntervalMinutes = ReconciliationIntervalMinutes,
            ReconciliationLookbackHours = ReconciliationLookbackHours,
            ReconciliationBatchSize = ReconciliationBatchSize,
            ExcludeSuspiciousFromLegitimateTraining = ExcludeSuspiciousFromLegitimateTraining,
            DiagnosticLevel = DiagnosticLevel,
            DisabledStores = new List<string>(DisabledStores ?? new List<string>()),
            QuarantineFolders = new Dictionary<string, string>(QuarantineFolders ?? new Dictionary<string, string>(), StringComparer.Ordinal),
        };
    }
}
