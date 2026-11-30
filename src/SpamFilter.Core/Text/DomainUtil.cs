using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SpamFilter.Core.Text
{
    /// <summary>Offline domain helpers (no DNS). Registrable-domain logic uses a compact list of common multi-label suffixes.</summary>
    public static class DomainUtil
    {
        private static readonly HashSet<string> MultiLabelSuffixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "co.uk", "org.uk", "ac.uk", "gov.uk", "ltd.uk", "plc.uk", "me.uk", "net.uk",
            "com.au", "net.au", "org.au", "edu.au", "gov.au", "co.nz", "org.nz", "net.nz",
            "co.za", "org.za", "com.br", "net.br", "org.br", "com.mx", "com.ar", "com.tr", "com.cn", "net.cn", "org.cn",
            "co.jp", "ne.jp", "or.jp", "co.kr", "or.kr", "com.sg", "com.hk", "com.tw", "co.in", "net.in", "org.in",
            "co.il", "com.pl", "com.ua", "co.at", "or.at", "com.es", "com.pt", "co.id", "com.my", "com.ph", "com.vn",
        };

        private static readonly HashSet<string> SuspiciousTlds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "top", "xyz", "click", "loan", "work", "zip", "mov", "gq", "tk", "ml", "cf", "ga", "country", "kim", "science",
            "party", "review", "trade", "date", "faith", "racing", "win", "bid", "stream", "download", "accountant", "cricket",
            "rest", "icu", "cyou", "buzz", "monster", "sbs", "cfd", "lol", "quest",
        };

        private static readonly HashSet<string> Shorteners = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "bit.ly", "tinyurl.com", "t.co", "goo.gl", "ow.ly", "is.gd", "buff.ly", "rebrand.ly", "cutt.ly", "shorturl.at",
            "tiny.cc", "rb.gy", "t.ly", "bl.ink", "s.id", "v.gd", "lnkd.in", "shorte.st", "adf.ly", "bit.do", "x.co", "qrco.de",
        };

        private static readonly HashSet<string> FreeMailDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "gmail.com", "googlemail.com", "yahoo.com", "ymail.com", "outlook.com", "hotmail.com", "live.com", "msn.com",
            "aol.com", "gmx.com", "gmx.net", "gmx.de", "web.de", "mail.com", "icloud.com", "me.com", "proton.me", "protonmail.com",
            "yandex.com", "yandex.ru", "mail.ru", "zoho.com", "freemail.example", "other-freemail.example",
        };

        public static string Normalize(string host)
        {
            if (string.IsNullOrWhiteSpace(host)) return string.Empty;
            var h = host.Trim().Trim('.').ToLowerInvariant();
            if (h.StartsWith("[", StringComparison.Ordinal) && h.EndsWith("]", StringComparison.Ordinal)) h = h.Substring(1, h.Length - 2);
            return h;
        }

        public static bool IsIpAddress(string host)
        {
            var h = Normalize(host);
            if (h.Length == 0) return false;
            if (h.IndexOf(':') >= 0) return h.All(c => c == ':' || c == '.' || Uri.IsHexDigit(c));
            var parts = h.Split('.');
            if (parts.Length == 4 && parts.All(p => p.Length > 0 && p.Length <= 3 && p.All(char.IsDigit)))
            {
                return parts.All(p => int.Parse(p, CultureInfo.InvariantCulture) <= 255);
            }
            // Single decimal or hex integer hosts (http://3232235777/) are also IP literals.
            return h.All(char.IsDigit) && h.Length >= 8 || (h.StartsWith("0x", StringComparison.Ordinal) && h.Length > 2 && h.Skip(2).All(Uri.IsHexDigit));
        }

        public static string RegistrableDomain(string host)
        {
            var h = Normalize(host);
            if (h.Length == 0 || IsIpAddress(h)) return h;
            var labels = h.Split('.');
            if (labels.Length <= 2) return h;
            var lastTwo = labels[labels.Length - 2] + "." + labels[labels.Length - 1];
            if (MultiLabelSuffixes.Contains(lastTwo)) return string.Join(".", labels.Skip(labels.Length - 3));
            return lastTwo;
        }

        public static string Tld(string host)
        {
            var h = Normalize(host);
            var dot = h.LastIndexOf('.');
            return dot >= 0 ? h.Substring(dot + 1) : string.Empty;
        }

        public static bool HasSuspiciousTld(string host) => SuspiciousTlds.Contains(Tld(host));

        public static bool IsShortener(string host)
        {
            var h = Normalize(host);
            if (h.StartsWith("www.", StringComparison.Ordinal)) h = h.Substring(4);
            return Shorteners.Contains(h);
        }

        public static bool IsFreeMail(string domain) => FreeMailDomains.Contains(Normalize(domain));

        public static bool SameRegistrableDomain(string a, string b)
        {
            var ra = RegistrableDomain(a);
            var rb = RegistrableDomain(b);
            return ra.Length > 0 && string.Equals(ra, rb, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True when <paramref name="host"/> equals <paramref name="domain"/> or is a sub-domain of it.</summary>
        public static bool IsSameOrSubdomain(string host, string domain)
        {
            var h = Normalize(host);
            var d = Normalize(domain);
            if (h.Length == 0 || d.Length == 0) return false;
            return h == d || h.EndsWith("." + d, StringComparison.Ordinal);
        }
    }
}
