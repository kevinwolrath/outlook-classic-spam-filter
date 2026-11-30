using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Model;
using SpamFilter.Core.Text;

namespace SpamFilter.Core.Training
{
    /// <summary>
    /// Feature extraction for the Bayesian model: words of subject and body, sender and link domains, attachment types and
    /// selected header traits. Tokens are hashed (truncated SHA-256) before storage so training data holds no readable text.
    /// </summary>
    public static class Tokenizer
    {
        public const int MaxWordsPerMessage = 3000;

        public static IReadOnlyCollection<string> HashedTokens(EmailMessage message) => HashedTokens(MessageAnalysis.Analyze(message));

        public static IReadOnlyCollection<string> HashedTokens(MessageAnalysis analysis) =>
            Tokens(analysis).Select(Hash).Distinct(StringComparer.Ordinal).OrderBy(h => h, StringComparer.Ordinal).ToArray();

        public static string Hash(string token) => Hashing.Sha256Hex(token, 16);

        public static IReadOnlyCollection<string> Tokens(MessageAnalysis analysis)
        {
            var tokens = new HashSet<string>(StringComparer.Ordinal);
            foreach (var word in Words(analysis.Subject)) tokens.Add("subject:" + word);
            var count = 0;
            foreach (var word in Words(analysis.BodyText))
            {
                if (++count > MaxWordsPerMessage) break;
                tokens.Add(word);
            }
            var m = analysis.Message;
            if (m.From != null && m.From.IsValid)
            {
                tokens.Add("from-addr:" + m.From.Address.ToLowerInvariant());
                tokens.Add("from-domain:" + DomainUtil.RegistrableDomain(m.From.Domain));
            }
            foreach (var name in Words(TextNormalizer.FoldHomoglyphs(m.From?.DisplayName ?? string.Empty))) tokens.Add("from-name:" + name);
            foreach (var reply in m.ReplyTo.Where(r => r.IsValid)) tokens.Add("reply-domain:" + DomainUtil.RegistrableDomain(reply.Domain));
            foreach (var url in analysis.Urls.Where(u => u.Host.Length > 0)) tokens.Add("url:" + DomainUtil.RegistrableDomain(url.Host));
            foreach (var a in m.Attachments.Where(a => a.Extension.Length > 0)) tokens.Add("attach-ext:" + a.Extension);
            if (m.Headers.Contains("List-Unsubscribe")) tokens.Add("hdr:list-unsubscribe");
            if (m.Headers.Contains("In-Reply-To")) tokens.Add("hdr:in-reply-to");
            var mailer = m.Headers.GetFirst("X-Mailer");
            if (!string.IsNullOrWhiteSpace(mailer)) tokens.Add("hdr:x-mailer:" + mailer.Trim().Split(' ')[0].ToLowerInvariant());
            if (analysis.Html.Links.Count > 0) tokens.Add("html:has-links");
            if (analysis.Html.RemoteImageCount > 0) tokens.Add("html:remote-images");
            if (string.IsNullOrWhiteSpace(m.TextBody) && !string.IsNullOrWhiteSpace(m.HtmlBody)) tokens.Add("html:only");
            return tokens;
        }

        public static IEnumerable<string> Words(string text)
        {
            if (string.IsNullOrEmpty(text)) yield break;
            var sb = new StringBuilder();
            foreach (var raw in text)
            {
                var c = char.ToLowerInvariant(raw);
                if (char.IsLetterOrDigit(c) || c == '$' || c == '%' || (c == '\'' && sb.Length > 0))
                {
                    sb.Append(c);
                    continue;
                }
                if (sb.Length > 0)
                {
                    var word = Finish(sb);
                    if (word != null) yield return word;
                    sb.Clear();
                }
            }
            if (sb.Length > 0)
            {
                var word = Finish(sb);
                if (word != null) yield return word;
            }
        }

        private static string Finish(StringBuilder sb)
        {
            var word = sb.ToString().Trim('\'');
            if (word.Length < 3) return null;
            if (word.Length > 30) return "skip:" + word[0] + (word.Length / 10 * 10);
            if (word.All(char.IsDigit)) return word.Length >= 5 ? "num:" + word.Length : null;
            return word;
        }
    }
}
