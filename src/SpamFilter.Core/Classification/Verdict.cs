using System;
using System.Collections.Generic;
using System.Linq;
using SpamFilter.Core.Model;
using SpamFilter.Core.Text;

namespace SpamFilter.Core.Classification
{
    public enum Verdict
    {
        Legitimate = 0,
        Suspicious = 1,
        Spam = 2,
    }

    public enum ListKind
    {
        Allow = 0,
        Block = 1,
    }

    public enum ListMatch
    {
        None = 0,
        Allowed = 1,
        Blocked = 2,
    }

    /// <summary>A human-readable explanation of one contribution to the score.</summary>
    public sealed class ClassificationReason
    {
        public ClassificationReason(string code, string description, double points)
        {
            Code = code ?? throw new ArgumentNullException(nameof(code));
            Description = description ?? string.Empty;
            Points = points;
        }

        /// <summary>Stable machine code, e.g. LINK_TEXT_MISMATCH.</summary>
        public string Code { get; }

        public string Description { get; }

        /// <summary>Rule points (positive = spam-like, negative = legitimate-like).</summary>
        public double Points { get; }

        public override string ToString() => Code + " (" + Points.ToString("+0.#;-0.#;0", System.Globalization.CultureInfo.InvariantCulture) + "): " + Description;
    }

    public sealed class ClassificationResult
    {
        public ClassificationResult(double score, Verdict verdict, IReadOnlyList<ClassificationReason> reasons, double? bayesProbability,
            double rulePoints, ListMatch listMatch, TimeSpan elapsed)
        {
            Score = score;
            Verdict = verdict;
            Reasons = reasons ?? Array.Empty<ClassificationReason>();
            BayesProbability = bayesProbability;
            RulePoints = rulePoints;
            ListMatch = listMatch;
            Elapsed = elapsed;
        }

        /// <summary>Normalised spam score 0–100.</summary>
        public double Score { get; }

        public Verdict Verdict { get; }

        public IReadOnlyList<ClassificationReason> Reasons { get; }

        /// <summary>Bayesian spam probability 0–1, or null while no training data exists.</summary>
        public double? BayesProbability { get; }

        public double RulePoints { get; }

        public ListMatch ListMatch { get; }

        public TimeSpan Elapsed { get; }

        public IEnumerable<string> ReasonCodes => Reasons.Select(r => r.Code);

        public string Summary => Verdict + " (" + Score.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + ")";
    }

    /// <summary>
    /// Sender allow/block lists. Entries are either full addresses ("user@example.com") or domains ("example.com",
    /// "@example.com"); a domain entry also covers its sub-domains. An allowlist match always wins over a blocklist match.
    /// </summary>
    public sealed class SenderLists
    {
        public static readonly SenderLists Empty = new SenderLists(Array.Empty<string>(), Array.Empty<string>());

        private readonly HashSet<string> _allowAddresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _allowDomains = new List<string>();
        private readonly HashSet<string> _blockAddresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _blockDomains = new List<string>();

        public SenderLists(IEnumerable<string> allow, IEnumerable<string> block)
        {
            foreach (var entry in allow ?? Enumerable.Empty<string>()) Add(entry, _allowAddresses, _allowDomains);
            foreach (var entry in block ?? Enumerable.Empty<string>()) Add(entry, _blockAddresses, _blockDomains);
        }

        public static string NormalizeEntry(string entry)
        {
            if (string.IsNullOrWhiteSpace(entry)) return string.Empty;
            var e = entry.Trim().Trim('<', '>').ToLowerInvariant();
            if (e.StartsWith("*.", StringComparison.Ordinal)) e = e.Substring(2);
            if (e.StartsWith("@", StringComparison.Ordinal)) e = e.Substring(1);
            return e.Trim('.');
        }

        public static bool IsValidEntry(string entry)
        {
            var e = NormalizeEntry(entry);
            if (e.Length == 0 || e.IndexOf(' ') >= 0) return false;
            var at = e.IndexOf('@');
            var domain = at >= 0 ? e.Substring(at + 1) : e;
            return domain.IndexOf('.') > 0 && (at < 0 || at > 0) && e.IndexOf('@', at + 1) < 0;
        }

        private static void Add(string entry, HashSet<string> addresses, List<string> domains)
        {
            var e = NormalizeEntry(entry);
            if (e.Length == 0) return;
            if (e.IndexOf('@') > 0) addresses.Add(e);
            else domains.Add(e);
        }

        public ListMatch Match(EmailAddress address) => Match(address?.Address);

        public ListMatch Match(string address)
        {
            if (string.IsNullOrWhiteSpace(address)) return ListMatch.None;
            var a = address.Trim().ToLowerInvariant();
            var at = a.LastIndexOf('@');
            var domain = at >= 0 ? a.Substring(at + 1) : string.Empty;
            if (_allowAddresses.Contains(a) || _allowDomains.Any(d => DomainUtil.IsSameOrSubdomain(domain, d))) return ListMatch.Allowed;
            if (_blockAddresses.Contains(a) || _blockDomains.Any(d => DomainUtil.IsSameOrSubdomain(domain, d))) return ListMatch.Blocked;
            return ListMatch.None;
        }
    }
}
