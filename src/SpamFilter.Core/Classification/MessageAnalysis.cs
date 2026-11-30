using System;
using System.Collections.Generic;
using System.Linq;
using SpamFilter.Core.Model;
using SpamFilter.Core.Text;

namespace SpamFilter.Core.Classification
{
    /// <summary>Derived, read-only view of a message shared by the rules and the tokenizer. Computed once per classification.</summary>
    public sealed class MessageAnalysis
    {
        private MessageAnalysis()
        {
        }

        public EmailMessage Message { get; private set; }

        public HtmlInfo Html { get; private set; } = HtmlInfo.Empty;

        /// <summary>Subject with invisible characters removed and NFKC applied.</summary>
        public string Subject { get; private set; } = string.Empty;

        /// <summary>Readable body text (plain-text part, or visible HTML text when there is no plain-text part), cleaned.</summary>
        public string BodyText { get; private set; } = string.Empty;

        /// <summary>Lower-case, homoglyph-folded, whitespace-collapsed subject + body used for phrase matching.</summary>
        public string SearchText { get; private set; } = string.Empty;

        public int InvisibleCharacterCount { get; private set; }

        public IReadOnlyList<UrlInfo> Urls { get; private set; } = Array.Empty<UrlInfo>();

        public string FromDomain => Message.From?.Domain ?? string.Empty;

        public static MessageAnalysis Analyze(EmailMessage message)
        {
            if (message == null) throw new ArgumentNullException(nameof(message));
            var html = HtmlAnalyzer.Analyze(message.HtmlBody);
            var rawText = !string.IsNullOrWhiteSpace(message.TextBody) ? message.TextBody : html.VisibleText;
            var analysis = new MessageAnalysis
            {
                Message = message,
                Html = html,
                Subject = TextNormalizer.Clean(message.Subject),
                BodyText = TextNormalizer.Clean(rawText),
                InvisibleCharacterCount = TextNormalizer.CountInvisible(message.Subject) + TextNormalizer.CountInvisible(message.TextBody)
                                          + TextNormalizer.CountInvisible(html.VisibleText),
            };
            var search = analysis.Subject + "\n" + analysis.BodyText;
            if (!string.IsNullOrWhiteSpace(message.TextBody) && html.VisibleText.Length > 0)
            {
                search += "\n" + TextNormalizer.Clean(html.VisibleText);
            }
            analysis.SearchText = CollapseWhitespace(TextNormalizer.FoldHomoglyphs(search).ToLowerInvariant());

            var urls = new List<UrlInfo>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var link in html.Links)
            {
                if (link.Href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) || link.Href.StartsWith("#", StringComparison.Ordinal)) continue;
                if (seen.Add(link.Href)) urls.Add(UrlInfo.Parse(link.Href));
            }
            foreach (var url in UrlInfo.ExtractFromText(message.TextBody).Concat(UrlInfo.ExtractFromText(html.VisibleText)))
            {
                if (seen.Add(url.Raw)) urls.Add(url);
            }
            analysis.Urls = urls;
            return analysis;
        }

        private static string CollapseWhitespace(string text)
        {
            var chars = new char[text.Length];
            var n = 0;
            var lastSpace = true;
            foreach (var c in text)
            {
                if (char.IsWhiteSpace(c))
                {
                    if (!lastSpace) chars[n++] = ' ';
                    lastSpace = true;
                }
                else
                {
                    chars[n++] = c;
                    lastSpace = false;
                }
            }
            return new string(chars, 0, n).Trim();
        }
    }
}
