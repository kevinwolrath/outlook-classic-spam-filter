using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SpamFilter.Core.Text
{
    /// <summary>Statically parsed URL. Parsing never resolves or contacts the host.</summary>
    public sealed class UrlInfo
    {
        private static readonly Regex TextUrl = new Regex(@"(?i)\b(?:https?://|www\.)[^\s<>""'\)\]\}]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private UrlInfo(string raw)
        {
            Raw = raw;
        }

        public string Raw { get; }

        public string Scheme { get; private set; } = string.Empty;

        public string Host { get; private set; } = string.Empty;

        public int? Port { get; private set; }

        public bool HasUserInfo { get; private set; }

        public string RegistrableDomain => DomainUtil.RegistrableDomain(Host);

        public bool IsIpHost => DomainUtil.IsIpAddress(Host);

        public bool IsPunycode => Host.StartsWith("xn--", StringComparison.Ordinal) || Host.IndexOf(".xn--", StringComparison.Ordinal) >= 0;

        public static UrlInfo Parse(string raw)
        {
            var info = new UrlInfo(raw ?? string.Empty);
            var s = (raw ?? string.Empty).Trim();
            if (s.Length == 0) return info;
            var schemeEnd = s.IndexOf(':');
            if (s.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            {
                info.Scheme = "http";
                s = "//" + s;
            }
            else if (schemeEnd > 0 && IsScheme(s.Substring(0, schemeEnd)))
            {
                info.Scheme = s.Substring(0, schemeEnd).ToLowerInvariant();
                s = s.Substring(schemeEnd + 1);
            }
            if (!s.StartsWith("//", StringComparison.Ordinal))
            {
                return info;
            }
            s = s.Substring(2);
            var end = s.IndexOfAny(new[] { '/', '?', '#', '\\' });
            var authority = end >= 0 ? s.Substring(0, end) : s;
            var at = authority.LastIndexOf('@');
            if (at >= 0)
            {
                info.HasUserInfo = true;
                authority = authority.Substring(at + 1);
            }
            var host = authority;
            if (host.StartsWith("[", StringComparison.Ordinal))
            {
                var close = host.IndexOf(']');
                if (close > 0)
                {
                    var rest = host.Substring(close + 1);
                    host = host.Substring(1, close - 1);
                    if (rest.StartsWith(":", StringComparison.Ordinal) && int.TryParse(rest.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p6)) info.Port = p6;
                }
            }
            else
            {
                var colon = host.LastIndexOf(':');
                if (colon > 0)
                {
                    if (int.TryParse(host.Substring(colon + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port)) info.Port = port;
                    host = host.Substring(0, colon);
                }
            }
            info.Host = DomainUtil.Normalize(host.TrimEnd('.', ',', ';'));
            return info;
        }

        private static bool IsScheme(string candidate)
        {
            if (candidate.Length == 0 || !char.IsLetter(candidate[0])) return false;
            foreach (var c in candidate)
            {
                if (!(char.IsLetterOrDigit(c) || c == '+' || c == '-' || c == '.')) return false;
            }
            return true;
        }

        public static IEnumerable<UrlInfo> ExtractFromText(string text)
        {
            if (string.IsNullOrEmpty(text)) yield break;
            foreach (Match m in TextUrl.Matches(text))
            {
                yield return Parse(m.Value.TrimEnd('.', ',', ';', ':', '!', '?'));
            }
        }

        public override string ToString() => Raw;
    }
}
