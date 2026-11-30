using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using SpamFilter.Core.Model;
using SpamFilter.Core.Text;

namespace SpamFilter.Core.Classification
{
    public sealed class AuthenticationResult
    {
        public static readonly AuthenticationResult Unknown = new AuthenticationResult();

        public bool HasTrustedResults { get; internal set; }

        public string AuthServId { get; internal set; } = string.Empty;

        /// <summary>pass, fail, softfail, neutral, none, temperror, permerror, policy — or null when not reported.</summary>
        public string Spf { get; internal set; }

        public string Dkim { get; internal set; }

        public string Dmarc { get; internal set; }

        /// <summary>Signing domains of passing DKIM signatures.</summary>
        public IReadOnlyList<string> DkimPassDomains { get; internal set; } = Array.Empty<string>();

        public string DmarcHeaderFrom { get; internal set; }

        public int IgnoredHeaderCount { get; internal set; }
    }

    /// <summary>
    /// Reads SPF/DKIM/DMARC outcomes from Authentication-Results (RFC 8601) and Received-SPF headers without trusting
    /// sender-supplied copies. Only headers located in the receiving server's own header block (above the second Received
    /// header) and whose authserv-id is trusted are used. Missing results are "unknown", never "failed".
    /// </summary>
    public static class AuthenticationAnalyzer
    {
        private static readonly Regex MethodResult = new Regex(@"^\s*(spf|dkim|dmarc|arc)\s*=\s*([a-zA-Z]+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex Property = new Regex(@"\b(header\.d|header\.i|header\.from|smtp\.mailfrom|header\.b)\s*=\s*([^\s;()]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex ReceivedBy = new Regex(@"\bby\s+([a-zA-Z0-9.\-]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static AuthenticationResult Analyze(HeaderCollection headers, IReadOnlyCollection<string> trustedAuthServIds)
        {
            if (headers == null || headers.Count == 0) return AuthenticationResult.Unknown;
            var receivedIndexes = headers.IndexesOf("Received").ToList();
            var boundary = receivedIndexes.Count >= 2 ? receivedIndexes[1] : headers.Count;
            var topReceivedBy = receivedIndexes.Count > 0 ? ExtractBy(headers[receivedIndexes[0]].Value) : string.Empty;
            var trusted = new HashSet<string>((trustedAuthServIds ?? Array.Empty<string>()).Select(s => s.Trim().ToLowerInvariant()), StringComparer.Ordinal);

            var result = new AuthenticationResult();
            var ignored = 0;
            var used = false;
            var dkimPass = new List<string>();

            for (var i = 0; i < headers.Count; i++)
            {
                var h = headers[i];
                var isAr = string.Equals(h.Name, "Authentication-Results", StringComparison.OrdinalIgnoreCase);
                var isSpf = string.Equals(h.Name, "Received-SPF", StringComparison.OrdinalIgnoreCase);
                if (!isAr && !isSpf) continue;

                if (isAr)
                {
                    var segments = SplitSegments(h.Value);
                    var authServId = segments.Count > 0 ? segments[0].Trim().Split(' ', '\t')[0].ToLowerInvariant() : string.Empty;
                    if (used || i >= boundary || !IsTrusted(authServId, trusted, topReceivedBy))
                    {
                        ignored++;
                        continue;
                    }
                    used = true;
                    result.HasTrustedResults = true;
                    result.AuthServId = authServId;
                    foreach (var segment in segments.Skip(1))
                    {
                        var m = MethodResult.Match(segment);
                        if (!m.Success) continue;
                        var method = m.Groups[1].Value.ToLowerInvariant();
                        var outcome = m.Groups[2].Value.ToLowerInvariant();
                        var props = Property.Matches(segment).Cast<Match>().ToDictionary(p => p.Groups[1].Value.ToLowerInvariant(), p => p.Groups[2].Value.Trim().ToLowerInvariant(), StringComparer.Ordinal);
                        switch (method)
                        {
                            case "spf":
                                result.Spf = Worse(result.Spf, outcome);
                                break;
                            case "dkim":
                                if (outcome == "pass" && props.TryGetValue("header.d", out var d)) dkimPass.Add(d);
                                else if (outcome == "pass" && props.TryGetValue("header.i", out var di)) dkimPass.Add(di.TrimStart('@').Split('@').Last());
                                result.Dkim = outcome == "pass" || result.Dkim == "pass" ? "pass" : Worse(result.Dkim, outcome);
                                break;
                            case "dmarc":
                                result.Dmarc = Worse(result.Dmarc, outcome);
                                if (props.TryGetValue("header.from", out var hf)) result.DmarcHeaderFrom = hf;
                                break;
                        }
                    }
                }
                else
                {
                    if (i >= boundary || result.Spf != null)
                    {
                        ignored++;
                        continue;
                    }
                    var outcome = h.Value.Trim().Split(' ', '\t', ';', '(')[0].ToLowerInvariant();
                    // Received-SPF carries no authserv-id; accept it only when it sits in the receiving server's block
                    // and that server is trusted (explicitly or as the top Received host).
                    if (trusted.Count > 0 && !trusted.Any(t => DomainUtil.SameRegistrableDomain(t, topReceivedBy)))
                    {
                        ignored++;
                        continue;
                    }
                    if (outcome.Length > 0)
                    {
                        result.Spf = outcome;
                        result.HasTrustedResults = true;
                    }
                }
            }
            result.IgnoredHeaderCount = ignored;
            result.DkimPassDomains = dkimPass;
            return result;
        }

        private static bool IsTrusted(string authServId, HashSet<string> trusted, string topReceivedBy)
        {
            if (authServId.Length == 0) return false;
            if (trusted.Count > 0) return trusted.Contains(authServId);
            return topReceivedBy.Length > 0 && DomainUtil.SameRegistrableDomain(authServId, topReceivedBy);
        }

        private static string ExtractBy(string received)
        {
            var m = ReceivedBy.Match(received ?? string.Empty);
            return m.Success ? m.Groups[1].Value.ToLowerInvariant() : string.Empty;
        }

        private static readonly string[] Severity = { "pass", "none", "neutral", "policy", "temperror", "permerror", "softfail", "fail" };

        private static string Worse(string current, string candidate)
        {
            if (current == null) return candidate;
            var a = Array.IndexOf(Severity, current);
            var b = Array.IndexOf(Severity, candidate);
            return b > a ? candidate : current;
        }

        private static List<string> SplitSegments(string value)
        {
            var segments = new List<string>();
            var depth = 0;
            var inQuotes = false;
            var start = 0;
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c == '"') inQuotes = !inQuotes;
                else if (!inQuotes && c == '(') depth++;
                else if (!inQuotes && c == ')' && depth > 0) depth--;
                else if (!inQuotes && depth == 0 && c == ';')
                {
                    segments.Add(value.Substring(start, i - start));
                    start = i + 1;
                }
            }
            segments.Add(value.Substring(start));
            return segments;
        }
    }
}
