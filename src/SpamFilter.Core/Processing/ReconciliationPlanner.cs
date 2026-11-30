using System;
using System.Collections.Generic;

namespace SpamFilter.Core.Processing
{
    /// <summary>
    /// Selects messages that no event delivered (bulk synchronisation, offline periods, add-in restarts). Bounded per pass
    /// so scans never monopolise Outlook; repeated passes converge on the full set.
    /// </summary>
    public sealed class ReconciliationPlanner
    {
        private readonly IProcessingLedger _ledger;
        private readonly Func<string, bool> _isInFlight;
        private readonly Func<FilterSettings> _settings;

        public ReconciliationPlanner(IProcessingLedger ledger, Func<string, bool> isInFlight, Func<FilterSettings> settings)
        {
            _ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
            _isInFlight = isInFlight ?? (_ => false);
            _settings = settings ?? FilterSettings.CreateDefault;
        }

        public IReadOnlyList<string> SelectUnprocessed(IEnumerable<string> messageKeys, int maxItems)
        {
            var selected = new List<string>();
            if (messageKeys == null || maxItems <= 0) return selected;
            var maxAttempts = _settings().MaxProcessingAttempts;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in messageKeys)
            {
                if (selected.Count >= maxItems) break;
                if (string.IsNullOrEmpty(key) || !seen.Add(key) || _isInFlight(key)) continue;
                var entry = _ledger.Get(key);
                if (entry == null || (entry.State == ProcessingState.Failed && entry.Attempts < maxAttempts))
                {
                    selected.Add(key);
                }
            }
            return selected;
        }
    }
}
