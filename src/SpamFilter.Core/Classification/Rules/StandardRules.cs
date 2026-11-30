using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using SpamFilter.Core.Text;

namespace SpamFilter.Core.Classification.Rules
{
    /// <summary>The built-in rule set, in evaluation order. Points are additive "evidence" (10 points ≈ one unit of log-odds).</summary>
    public static class StandardRules
    {
        public static IReadOnlyList<IRule> Create() => new IRule[]
        {
            new AuthenticationRule(),
            new SenderRule(),
            new SubjectRule(),
            new PhraseRule(),
            new UrlRule(),
            new HtmlRule(),
            new ObfuscationRule(),
            new AttachmentRule(),
        };

        internal static string Pct(double value) => value.ToString("0", CultureInfo.InvariantCulture);
    }

    public sealed class AuthenticationRule : IRule
    {
        public void Evaluate(MessageAnalysis analysis, RuleContext context)
        {
            var auth = AuthenticationAnalyzer.Analyze(analysis.Message.Headers, context.Settings.TrustedAuthServIds);
            context.Authentication = auth;
            if (auth.IgnoredHeaderCount > 0)
            {
                context.Add("AUTH_HEADER_IGNORED", $"Ignored {auth.IgnoredHeaderCount} authentication header(s) not added by your own mail server", 0);
            }
            if (!auth.HasTrustedResults)
            {
                context.Add("AUTH_UNKNOWN", "No authentication results from your mail server (SPF/DKIM/DMARC treated as unknown, not failed)", 0);
                return;
            }
            var fromDomain = analysis.FromDomain;
            switch (auth.Spf)
            {
                case "fail":
                    context.Add("AUTH_SPF_FAIL", "SPF failed: the sending server is not authorised for the sender's domain", 12);
                    break;
                case "softfail":
                    context.Add("AUTH_SPF_SOFTFAIL", "SPF soft-failed for the sender's domain", 4);
                    break;
                case "pass":
                    context.Add("AUTH_SPF_PASS", "SPF passed", -2);
                    break;
            }
            if (auth.Dkim == "fail" || auth.Dkim == "permerror")
            {
                context.Add("AUTH_DKIM_FAIL", "DKIM signature verification failed", 10);
            }
            else if (auth.Dkim == "pass" && auth.DkimPassDomains.Any(d => DomainUtil.SameRegistrableDomain(d, fromDomain)))
            {
                context.Add("AUTH_DKIM_PASS", "Valid DKIM signature from the sender's domain", -3);
            }
            if (auth.Dmarc == "fail")
            {
                context.Add("AUTH_DMARC_FAIL", "DMARC failed: the From domain could not be authenticated", 25);
            }
            else if (auth.Dmarc == "pass")
            {
                var aligned = string.IsNullOrEmpty(auth.DmarcHeaderFrom) || DomainUtil.SameRegistrableDomain(auth.DmarcHeaderFrom, fromDomain);
                if (aligned) context.Add("AUTH_DMARC_PASS", "DMARC passed for the From domain", -10);
            }
        }
    }

    public sealed class SenderRule : IRule
    {
        private static readonly Regex EmbeddedAddress = new Regex(@"[A-Za-z0-9._%+\-]+@([A-Za-z0-9.\-]+\.[A-Za-z]{2,})", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly (string Brand, string[] Domains)[] Brands =
        {
            ("microsoft", new[] { "microsoft", "office", "outlook", "live", "office365", "sharepoint", "onmicrosoft", "skype" }),
            ("office 365", new[] { "microsoft", "office", "office365", "onmicrosoft" }),
            ("microsoft 365", new[] { "microsoft", "office", "office365", "onmicrosoft" }),
            ("outlook", new[] { "microsoft", "outlook", "office", "live" }),
            ("onedrive", new[] { "microsoft", "onedrive", "live" }),
            ("sharepoint", new[] { "microsoft", "sharepoint", "onmicrosoft" }),
            ("paypal", new[] { "paypal" }),
            ("apple", new[] { "apple", "icloud" }),
            ("icloud", new[] { "apple", "icloud" }),
            ("amazon", new[] { "amazon", "amazonaws" }),
            ("google", new[] { "google", "gmail", "youtube" }),
            ("dhl", new[] { "dhl" }),
            ("fedex", new[] { "fedex" }),
            ("usps", new[] { "usps" }),
            ("netflix", new[] { "netflix" }),
            ("docusign", new[] { "docusign" }),
            ("dropbox", new[] { "dropbox" }),
            ("linkedin", new[] { "linkedin" }),
            ("facebook", new[] { "facebook", "meta", "facebookmail" }),
            ("instagram", new[] { "instagram", "facebookmail" }),
            ("wells fargo", new[] { "wellsfargo", "wf" }),
            ("bank of america", new[] { "bankofamerica", "bofa" }),
            ("citibank", new[] { "citi", "citibank" }),
            ("hsbc", new[] { "hsbc" }),
            ("barclays", new[] { "barclays" }),
            ("american express", new[] { "americanexpress", "aexp", "amex" }),
            ("adobe", new[] { "adobe" }),
            ("coinbase", new[] { "coinbase" }),
            ("binance", new[] { "binance" }),
            ("norton", new[] { "norton", "nortonlifelock", "gen" }),
            ("mcafee", new[] { "mcafee" }),
        };

        public void Evaluate(MessageAnalysis analysis, RuleContext context)
        {
            var m = analysis.Message;
            var from = m.From;
            if (from == null || !from.IsValid)
            {
                context.Add("MISSING_FROM", "The sender address is missing or malformed", 10);
            }
            if (string.IsNullOrWhiteSpace(m.InternetMessageId))
            {
                context.Add("MISSING_MESSAGE_ID", "The message has no Message-ID header", 6);
            }
            if (from != null && from.IsValid)
            {
                var replyMismatch = m.ReplyTo.FirstOrDefault(r => r.IsValid && !DomainUtil.SameRegistrableDomain(r.Domain, from.Domain));
                if (replyMismatch != null)
                {
                    context.Add("REPLY_TO_MISMATCH", $"Replies go to a different domain ({replyMismatch.Domain}) than the sender ({from.Domain})", 10);
                    if (DomainUtil.IsFreeMail(replyMismatch.Domain) && !DomainUtil.IsFreeMail(from.Domain))
                    {
                        context.Add("REPLY_TO_FREEMAIL", "Replies are redirected to a free-mail mailbox", 5);
                    }
                }

                var display = TextNormalizer.FoldHomoglyphs(TextNormalizer.Clean(from.DisplayName));
                var embedded = EmbeddedAddress.Match(display);
                if (embedded.Success && !DomainUtil.SameRegistrableDomain(embedded.Groups[1].Value, from.Domain))
                {
                    context.Add("DISPLAY_NAME_EMAIL_MISMATCH", $"The display name shows an address at {embedded.Groups[1].Value.ToLowerInvariant()} but the message comes from {from.Domain}", 20);
                }
                var lowered = " " + Regex.Replace(display.ToLowerInvariant(), @"[^a-z0-9]+", " ") + " ";
                var registrable = DomainUtil.RegistrableDomain(from.Domain).Replace("-", string.Empty).Replace(".", string.Empty);
                foreach (var (brand, domains) in Brands)
                {
                    if (lowered.IndexOf(" " + brand + " ", StringComparison.Ordinal) < 0) continue;
                    if (domains.Any(d => registrable.IndexOf(d, StringComparison.Ordinal) >= 0)) break;
                    context.Add("DISPLAY_NAME_BRAND_SPOOF", $"The display name claims to be {CultureInfo.InvariantCulture.TextInfo.ToTitleCase(brand)} but the message comes from {from.Domain}", 25);
                    break;
                }
            }
        }
    }

    public sealed class SubjectRule : IRule
    {
        private static readonly Regex ReplyPrefix = new Regex(@"^\s*(re|aw|sv|antw|vs)\s*(\[\d+\])?\s*:", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public void Evaluate(MessageAnalysis analysis, RuleContext context)
        {
            var subject = analysis.Subject;
            var letters = subject.Count(char.IsLetter);
            var upper = subject.Count(char.IsUpper);
            if (letters >= 8 && upper >= letters * 0.7)
            {
                context.Add("SUBJECT_ALL_CAPS", "The subject is written in capital letters", 8);
            }
            if (subject.Contains("!!!") || subject.Contains("$$$") || subject.Count(c => c == '!') >= 3 || subject.Contains("???"))
            {
                context.Add("SUBJECT_EXCESSIVE_PUNCTUATION", "The subject uses excessive punctuation", 6);
            }
            if (ReplyPrefix.IsMatch(subject) && !analysis.Message.Headers.Contains("In-Reply-To") && !analysis.Message.Headers.Contains("References"))
            {
                context.Add("FAKE_REPLY_SUBJECT", "The subject pretends to be a reply but the message is not part of any conversation", 12);
            }
        }
    }

    public sealed class PhraseRule : IRule
    {
        public const double SpamPhraseCap = 20;
        public const double PhishingPhraseCap = 24;

        private static readonly (string Phrase, double Points)[] SpamPhrases =
        {
            ("you have won", 8), ("claim your prize", 8), ("dear winner", 8), ("lottery", 5), ("jackpot", 5), ("100% free", 6),
            ("act now", 5), ("limited time", 4), ("click here", 4), ("risk-free", 5), ("risk free", 5), ("no credit check", 6),
            ("pre-approved", 5), ("guaranteed approval", 6), ("bank details", 6), ("processing fee", 6), ("next of kin", 8),
            ("beneficiary", 4), ("wire transfer", 4), ("western union", 8), ("moneygram", 8), ("no prescription", 8), ("viagra", 8),
            ("cialis", 8), ("guaranteed returns", 6), ("passive income", 5), ("financial freedom", 5), ("double your", 5),
            ("earn money", 5), ("work from home", 4), ("dear friend", 5), ("strictly confidential", 5), ("congratulations", 3),
            ("order now", 3), ("free gift", 5), ("special promotion", 3), ("car warranty", 5), ("extended warranty", 5),
            ("final notice", 4), ("this is not spam", 8), ("100% guaranteed", 6), ("million dollars", 6), ("cash bonus", 5),
        };

        private static readonly (string Phrase, double Points)[] PhishingPhrases =
        {
            ("verify your account", 8), ("account has been suspended", 8), ("account will be closed", 8), ("account will be suspended", 8),
            ("confirm your password", 10), ("unusual sign-in activity", 8), ("unusual sign in activity", 8), ("suspicious activity", 5),
            ("update your payment", 8), ("confirm your identity", 8), ("verify your identity", 8), ("your password expires", 8),
            ("password will expire", 8), ("confirm your address", 6), ("redelivery fee", 6), ("reactivate your account", 8),
            ("mailbox is full", 8), ("mailbox quota", 6), ("payment is required immediately", 6), ("avoid legal action", 6),
            ("validate your account", 8), ("unlock your account", 6), ("login to your account", 5), ("re-enter your password", 10),
        };

        public void Evaluate(MessageAnalysis analysis, RuleContext context)
        {
            var text = analysis.SearchText;
            var spamTotal = 0.0;
            foreach (var (phrase, points) in SpamPhrases.Concat(context.Settings.CustomSpamPhrases.Select(p => (p.ToLowerInvariant(), 5.0))))
            {
                if (spamTotal >= SpamPhraseCap) break;
                if (!ContainsPhrase(text, phrase)) continue;
                var awarded = Math.Min(points, SpamPhraseCap - spamTotal);
                spamTotal += awarded;
                context.Add("SPAM_PHRASE", $"Contains a common spam phrase: \"{phrase}\"", awarded);
            }
            var phishTotal = 0.0;
            foreach (var (phrase, points) in PhishingPhrases)
            {
                if (phishTotal >= PhishingPhraseCap) break;
                if (!ContainsPhrase(text, phrase)) continue;
                var awarded = Math.Min(points, PhishingPhraseCap - phishTotal);
                phishTotal += awarded;
                context.Add("PHISHING_PHRASE", $"Contains a phrase typical of credential phishing: \"{phrase}\"", awarded);
            }
        }

        private static bool ContainsPhrase(string text, string phrase)
        {
            var index = 0;
            while ((index = text.IndexOf(phrase, index, StringComparison.Ordinal)) >= 0)
            {
                var beforeOk = index == 0 || !char.IsLetterOrDigit(text[index - 1]);
                var after = index + phrase.Length;
                var afterOk = after >= text.Length || !char.IsLetterOrDigit(text[after]);
                if (beforeOk && afterOk) return true;
                index = after;
            }
            return false;
        }
    }

    public sealed class UrlRule : IRule
    {
        private static readonly Regex LooksLikeUrl = new Regex(@"^(?:https?://)?(?:[a-z0-9](?:[a-z0-9\-]*[a-z0-9])?\.)+[a-z]{2,24}(?:[:/?#]\S*)?$", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public void Evaluate(MessageAnalysis analysis, RuleContext context)
        {
            var urls = analysis.Urls;
            var ipUrl = urls.FirstOrDefault(u => u.IsIpHost);
            if (ipUrl != null) context.Add("URL_IP_HOST", $"Links to a bare IP address ({ipUrl.Host}) instead of a domain name", 15);
            var shortener = urls.FirstOrDefault(u => DomainUtil.IsShortener(u.Host));
            if (shortener != null) context.Add("URL_SHORTENER", $"Uses a URL shortener ({shortener.Host}) that hides the real destination", 10);
            var puny = urls.FirstOrDefault(u => u.IsPunycode);
            if (puny != null) context.Add("URL_PUNYCODE", $"Links to an internationalised (punycode) domain that may imitate another ({puny.Host})", 10);
            if (urls.Any(u => u.HasUserInfo)) context.Add("URL_USERINFO", "A link hides its real destination behind an '@' sign", 15);
            if (urls.Any(u => u.Port.HasValue && u.Port != 80 && u.Port != 443)) context.Add("URL_NONSTANDARD_PORT", "A link uses an unusual network port", 5);
            if (analysis.Html.Links.Any(l => l.Href.TrimStart().StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) || l.Href.TrimStart().StartsWith("data:", StringComparison.OrdinalIgnoreCase)))
            {
                context.Add("URL_SCRIPT_SCHEME", "A link uses a javascript: or data: address", 15);
            }

            var suspiciousHost = DomainUtil.HasSuspiciousTld(analysis.FromDomain) ? analysis.FromDomain : urls.Select(u => u.Host).FirstOrDefault(DomainUtil.HasSuspiciousTld);
            if (!string.IsNullOrEmpty(suspiciousHost)) context.Add("SUSPICIOUS_TLD", $"Uses a domain ending frequently abused for spam (.{DomainUtil.Tld(suspiciousHost)})", 5);

            var distinct = urls.Select(u => u.Raw).Distinct(StringComparer.Ordinal).Count();
            if (distinct > 30) context.Add("MANY_LINKS", $"Contains an unusually large number of links ({distinct})", 3);

            foreach (var link in analysis.Html.Links)
            {
                var text = (link.Text ?? string.Empty).Trim().Trim('<', '>', '[', ']', '(', ')');
                if (text.Length == 0 || !LooksLikeUrl.IsMatch(text)) continue;
                var shown = UrlInfo.Parse(text.IndexOf("://", StringComparison.Ordinal) > 0 ? text : "http://" + text);
                var target = UrlInfo.Parse(link.Href);
                if (target.Host.Length == 0 || shown.Host.Length == 0) continue;
                if (!DomainUtil.SameRegistrableDomain(shown.Host, target.Host))
                {
                    context.Add("LINK_TEXT_MISMATCH", $"A link displays {shown.Host} but actually leads to {target.Host}", 20);
                    break;
                }
            }
        }
    }

    public sealed class HtmlRule : IRule
    {
        public void Evaluate(MessageAnalysis analysis, RuleContext context)
        {
            var html = analysis.Html;
            if (string.IsNullOrWhiteSpace(analysis.Message.HtmlBody)) return;
            var hiddenWords = html.HiddenText.Split(new[] { ' ', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetter));
            if (hiddenWords >= 3)
            {
                context.Add("HTML_HIDDEN_TEXT", $"Contains {hiddenWords} words of invisible text, a technique used to fool filters", 15);
            }
            if (html.NumericEntityAlphanumericCount >= 10)
            {
                context.Add("OBFUSCATION_HTML_ENTITIES", $"Ordinary letters are disguised as {html.NumericEntityAlphanumericCount} HTML character codes", 12);
            }
            if (html.TrackingPixelCount > 0)
            {
                context.Add("HTML_TRACKING_PIXEL", "Contains a tracking pixel (remote image not downloaded)", 2);
            }
            if (html.FormCount > 0)
            {
                context.Add("HTML_FORM", "Contains an embedded form that could collect data", 10);
            }
            if (html.HasScript)
            {
                context.Add("HTML_SCRIPT", "Contains script code (never executed)", 5);
            }
            if (html.ImageCount > 0 && html.VisibleText.Length < 20 && string.IsNullOrWhiteSpace(analysis.Message.TextBody))
            {
                context.Add("HTML_IMAGE_ONLY", "The message consists of images with almost no text", 8);
            }
        }
    }

    public sealed class ObfuscationRule : IRule
    {
        public void Evaluate(MessageAnalysis analysis, RuleContext context)
        {
            if (analysis.InvisibleCharacterCount >= 3)
            {
                context.Add("OBFUSCATION_ZERO_WIDTH", $"Contains {analysis.InvisibleCharacterCount} invisible characters used to break up words", 15);
            }
            var m = analysis.Message;
            if (TextNormalizer.HasMixedScriptWord(m.Subject) || TextNormalizer.HasMixedScriptWord(m.From?.DisplayName)
                || TextNormalizer.HasMixedScriptWord(analysis.BodyText))
            {
                context.Add("OBFUSCATION_MIXED_SCRIPT", "Words mix Latin with look-alike Cyrillic or Greek letters", 20);
            }
        }
    }

    public sealed class AttachmentRule : IRule
    {
        private static readonly HashSet<string> Executable = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "exe", "scr", "com", "pif", "bat", "cmd", "vbs", "vbe", "js", "jse", "wsf", "wsh", "hta", "msi", "msp", "ps1", "psm1",
            "jar", "lnk", "reg", "cpl", "dll", "iso", "img", "vhd", "vhdx", "appx", "msix", "scf", "url", "inf", "chm", "application",
            "gadget", "sct", "msc", "appref-ms", "one", "xll",
        };

        private static readonly HashSet<string> DocumentLike = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "jpg", "jpeg", "png", "gif", "txt", "rtf", "zip", "csv", "mp3", "mp4",
        };

        private static readonly HashSet<string> Macro = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "docm", "xlsm", "pptm", "dotm", "xltm", "xlam", "potm", "ppam", "xlsb" };

        private static readonly HashSet<string> Archive = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "zip", "rar", "7z", "gz", "tar", "ace", "cab", "arj", "tgz", "bz2", "xz", "z" };

        private static readonly HashSet<string> HtmlLike = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "htm", "html", "shtml", "xhtml", "svg", "mht", "mhtml" };

        public void Evaluate(MessageAnalysis analysis, RuleContext context)
        {
            var attachments = analysis.Message.Attachments.Where(a => a.FileName.Length > 0).ToList();
            var exe = attachments.FirstOrDefault(a => Executable.Contains(a.Extension));
            if (exe != null)
            {
                context.Add("ATTACHMENT_EXECUTABLE", $"Has a potentially dangerous attachment type: {exe.FileName} (never opened)", 40);
            }
            var doubled = attachments.FirstOrDefault(a =>
            {
                var parts = a.FileName.Trim().Split('.');
                return parts.Length >= 3 && DocumentLike.Contains(parts[parts.Length - 2].Trim()) && (Executable.Contains(a.Extension) || Macro.Contains(a.Extension) || HtmlLike.Contains(a.Extension));
            });
            if (doubled != null)
            {
                context.Add("ATTACHMENT_DOUBLE_EXTENSION", $"An attachment disguises its real type with a double extension: {doubled.FileName}", 15);
            }
            var macro = attachments.FirstOrDefault(a => Macro.Contains(a.Extension));
            if (macro != null) context.Add("ATTACHMENT_MACRO", $"Has a macro-enabled Office attachment: {macro.FileName}", 20);
            var htmlAttachment = attachments.FirstOrDefault(a => HtmlLike.Contains(a.Extension));
            if (htmlAttachment != null) context.Add("ATTACHMENT_HTML", $"Has a web page attachment, often used for fake login pages: {htmlAttachment.FileName}", 10);
            var archive = attachments.FirstOrDefault(a => Archive.Contains(a.Extension));
            if (archive != null) context.Add("ATTACHMENT_ARCHIVE", $"Has a compressed archive attachment: {archive.FileName}", 3);
        }
    }
}
