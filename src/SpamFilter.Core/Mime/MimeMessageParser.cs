using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SpamFilter.Core.Model;

namespace SpamFilter.Core.Mime
{
    /// <summary>
    /// Tolerant RFC 5322 / MIME parser producing an <see cref="EmailMessage"/>. It never throws for malformed input
    /// and never resolves external references. Attachment payloads are decoded only to measure their size and are then
    /// discarded.
    /// </summary>
    public static class MimeMessageParser
    {
        private const int MaxDepth = 8;
        private const int MaxParts = 200;
        private const int MaxBodyChars = 1024 * 1024;

        public static EmailMessage Parse(string rawMessage)
        {
            rawMessage = rawMessage ?? string.Empty;
            try
            {
                SplitHeaderAndBody(rawMessage, out var headerBlock, out var body);
                var headers = ParseHeaders(headerBlock);
                var collector = new PartCollector();
                try
                {
                    ParseEntity(headers, body, collector, 0);
                }
                catch (Exception)
                {
                    // Keep whatever was collected; a broken body must not lose the headers.
                }
                return Build(headers, collector);
            }
            catch (Exception)
            {
                return new EmailMessage { TextBody = Truncate(rawMessage) };
            }
        }

        /// <summary>Builds a message from transport headers plus bodies obtained elsewhere (e.g. from Outlook).</summary>
        public static EmailMessage FromParts(string transportHeaders, string subject, EmailAddress from, string textBody, string htmlBody,
            IReadOnlyList<AttachmentInfo> attachments, string internetMessageId, DateTimeOffset? date)
        {
            var headers = ParseHeaders(transportHeaders ?? string.Empty);
            var replyTo = ParseAddressList(DecodeHeaderValue(headers.GetFirst("Reply-To")));
            var to = ParseAddressList(DecodeHeaderValue(headers.GetFirst("To")));
            var mid = !string.IsNullOrWhiteSpace(internetMessageId) ? internetMessageId : (headers.GetFirst("Message-ID") ?? string.Empty);
            var headerFrom = ParseAddressList(DecodeHeaderValue(headers.GetFirst("From"))).FirstOrDefault();
            var effectiveFrom = from != null && from.IsValid ? MergeDisplayName(from, headerFrom) : (headerFrom ?? from ?? new EmailAddress(string.Empty));
            return new EmailMessage
            {
                Headers = headers,
                Subject = subject ?? DecodeHeaderValue(headers.GetFirst("Subject")) ?? string.Empty,
                From = effectiveFrom,
                ReplyTo = replyTo,
                To = to,
                InternetMessageId = mid.Trim(),
                Date = date ?? ParseDate(headers.GetFirst("Date")),
                TextBody = Truncate(textBody),
                HtmlBody = Truncate(htmlBody),
                Attachments = attachments ?? Array.Empty<AttachmentInfo>(),
            };
        }

        private static EmailAddress MergeDisplayName(EmailAddress from, EmailAddress headerFrom)
        {
            if (from.DisplayName.Length > 0 || headerFrom == null) return from;
            return new EmailAddress(from.Address, headerFrom.DisplayName);
        }

        public static HeaderCollection ParseHeaders(string headerBlock)
        {
            var headers = new List<Header>();
            if (string.IsNullOrEmpty(headerBlock)) return new HeaderCollection(headers);
            string name = null;
            var value = new StringBuilder();
            foreach (var rawLine in headerBlock.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                if (rawLine.Length == 0) break;
                if ((rawLine[0] == ' ' || rawLine[0] == '\t') && name != null)
                {
                    value.Append(' ').Append(rawLine.Trim());
                    continue;
                }
                if (name != null) headers.Add(new Header(name, value.ToString().Trim()));
                var colon = rawLine.IndexOf(':');
                if (colon <= 0)
                {
                    name = null;
                    value.Clear();
                    continue;
                }
                name = rawLine.Substring(0, colon).Trim();
                value.Clear().Append(rawLine.Substring(colon + 1).Trim());
            }
            if (name != null) headers.Add(new Header(name, value.ToString().Trim()));
            return new HeaderCollection(headers);
        }

        private static void SplitHeaderAndBody(string raw, out string headers, out string body)
        {
            var normalized = raw.Replace("\r\n", "\n");
            var idx = normalized.IndexOf("\n\n", StringComparison.Ordinal);
            if (idx < 0)
            {
                headers = normalized;
                body = string.Empty;
                return;
            }
            headers = normalized.Substring(0, idx);
            body = normalized.Substring(idx + 2);
        }

        private sealed class PartCollector
        {
            public readonly StringBuilder Text = new StringBuilder();
            public readonly StringBuilder Html = new StringBuilder();
            public readonly List<AttachmentInfo> Attachments = new List<AttachmentInfo>();
            public int Parts;
        }

        private static void ParseEntity(HeaderCollection headers, string body, PartCollector collector, int depth)
        {
            if (depth > MaxDepth || ++collector.Parts > MaxParts) return;
            var contentType = ContentField.Parse(headers.GetFirst("Content-Type") ?? "text/plain");
            var disposition = ContentField.Parse(headers.GetFirst("Content-Disposition") ?? string.Empty);
            var encoding = (headers.GetFirst("Content-Transfer-Encoding") ?? "7bit").Trim().ToLowerInvariant();
            var fileName = DecodeHeaderValue(disposition.GetParameter("filename") ?? contentType.GetParameter("name"));

            if (contentType.MediaType.StartsWith("multipart/", StringComparison.Ordinal))
            {
                var boundary = contentType.GetParameter("boundary");
                if (string.IsNullOrEmpty(boundary))
                {
                    AppendText(collector.Text, body);
                    return;
                }
                foreach (var part in SplitMultipart(body, boundary))
                {
                    SplitHeaderAndBody(part, out var partHeaders, out var partBody);
                    if (part.StartsWith("\n", StringComparison.Ordinal))
                    {
                        // Part without headers: defaults apply (text/plain).
                        partHeaders = string.Empty;
                        partBody = part.Substring(1);
                    }
                    ParseEntity(ParseHeaders(partHeaders), partBody, collector, depth + 1);
                }
                return;
            }

            var isAttachment = disposition.MediaType == "attachment" || (!string.IsNullOrEmpty(fileName) && disposition.MediaType != "inline")
                               || contentType.MediaType == "message/rfc822"
                               || !(contentType.MediaType.StartsWith("text/", StringComparison.Ordinal));
            var bytes = DecodeTransfer(body, encoding);

            if (isAttachment)
            {
                if (string.IsNullOrEmpty(fileName) && contentType.MediaType == "message/rfc822") fileName = "attached-message.eml";
                if (string.IsNullOrEmpty(fileName) && contentType.MediaType.StartsWith("image/", StringComparison.Ordinal) && disposition.MediaType != "attachment")
                {
                    // Inline images referenced by the HTML body (cid:); recorded without a name.
                    collector.Attachments.Add(new AttachmentInfo(string.Empty, contentType.MediaType, bytes.Length));
                    return;
                }
                collector.Attachments.Add(new AttachmentInfo(fileName ?? string.Empty, contentType.MediaType, bytes.Length));
                return;
            }

            var text = DecodeCharset(bytes, contentType.GetParameter("charset"));
            if (contentType.MediaType == "text/html")
            {
                AppendText(collector.Html, text);
            }
            else
            {
                AppendText(collector.Text, text);
            }
        }

        private static void AppendText(StringBuilder target, string text)
        {
            if (string.IsNullOrEmpty(text) || target.Length >= MaxBodyChars) return;
            if (target.Length > 0) target.Append('\n');
            target.Append(text.Length + target.Length > MaxBodyChars ? text.Substring(0, MaxBodyChars - target.Length) : text);
        }

        private static IEnumerable<string> SplitMultipart(string body, string boundary)
        {
            var delimiter = "--" + boundary;
            var lines = body.Split('\n');
            StringBuilder current = null;
            foreach (var line in lines)
            {
                var trimmed = line.TrimEnd('\r', ' ', '\t');
                if (trimmed == delimiter + "--")
                {
                    if (current != null) yield return TrimPart(current);
                    yield break;
                }
                if (trimmed == delimiter)
                {
                    if (current != null) yield return TrimPart(current);
                    current = new StringBuilder();
                    continue;
                }
                current?.Append(line).Append('\n');
            }
            if (current != null) yield return TrimPart(current);
        }

        private static string TrimPart(StringBuilder sb)
        {
            var s = sb.ToString();
            return s.EndsWith("\n", StringComparison.Ordinal) ? s.Substring(0, s.Length - 1) : s;
        }

        private static byte[] DecodeTransfer(string body, string encoding)
        {
            switch (encoding)
            {
                case "base64":
                    return DecodeBase64Lenient(body);
                case "quoted-printable":
                    return DecodeQuotedPrintable(body, false);
                default:
                    return Encoding.UTF8.GetBytes(body);
            }
        }

        private static byte[] DecodeBase64Lenient(string body)
        {
            var clean = new StringBuilder(body.Length);
            foreach (var c in body)
            {
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '+' || c == '/') clean.Append(c);
            }
            while (clean.Length % 4 != 0)
            {
                if (clean.Length % 4 == 1) clean.Length -= 1;
                else clean.Append('=');
            }
            try
            {
                return Convert.FromBase64String(clean.ToString());
            }
            catch (FormatException)
            {
                return Array.Empty<byte>();
            }
        }

        internal static byte[] DecodeQuotedPrintable(string input, bool underscoreIsSpace)
        {
            var output = new MemoryStream(input.Length);
            for (var i = 0; i < input.Length; i++)
            {
                var c = input[i];
                if (c == '=' && i + 1 < input.Length)
                {
                    if (input[i + 1] == '\n')
                    {
                        i++;
                        continue;
                    }
                    if (input[i + 1] == '\r' && i + 2 < input.Length && input[i + 2] == '\n')
                    {
                        i += 2;
                        continue;
                    }
                    if (i + 2 < input.Length && IsHex(input[i + 1]) && IsHex(input[i + 2]))
                    {
                        output.WriteByte((byte)Convert.ToInt32(input.Substring(i + 1, 2), 16));
                        i += 2;
                        continue;
                    }
                }
                if (underscoreIsSpace && c == '_')
                {
                    output.WriteByte(0x20);
                    continue;
                }
                var bytes = Encoding.UTF8.GetBytes(c.ToString());
                output.Write(bytes, 0, bytes.Length);
            }
            return output.ToArray();
        }

        private static bool IsHex(char c) => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

        internal static string DecodeCharset(byte[] bytes, string charset)
        {
            var encoding = ResolveEncoding(charset);
            try
            {
                return encoding.GetString(bytes);
            }
            catch (Exception)
            {
                return Encoding.UTF8.GetString(bytes);
            }
        }

        private static Encoding ResolveEncoding(string charset)
        {
            if (string.IsNullOrWhiteSpace(charset)) return new UTF8Encoding(false, false);
            var name = charset.Trim().Trim('"').ToLowerInvariant();
            if (name == "utf-8" || name == "utf8" || name == "us-ascii" || name == "ascii") return new UTF8Encoding(false, false);
            try
            {
                return Encoding.GetEncoding(name);
            }
            catch (Exception)
            {
                if (name.StartsWith("iso-8859", StringComparison.Ordinal) || name.StartsWith("windows-125", StringComparison.Ordinal) || name == "latin1")
                {
                    return Latin1Encoding.Instance;
                }
                return new UTF8Encoding(false, false);
            }
        }

        /// <summary>ISO-8859-1 fallback for runtimes without code-page providers (bytes map 1:1 to code points).</summary>
        private sealed class Latin1Encoding : Encoding
        {
            public static readonly Latin1Encoding Instance = new Latin1Encoding();
            public override int GetByteCount(char[] chars, int index, int count) => count;
            public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex)
            {
                for (var i = 0; i < charCount; i++) bytes[byteIndex + i] = chars[charIndex + i] > 0xFF ? (byte)'?' : (byte)chars[charIndex + i];
                return charCount;
            }
            public override int GetCharCount(byte[] bytes, int index, int count) => count;
            public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
            {
                for (var i = 0; i < byteCount; i++) chars[charIndex + i] = (char)bytes[byteIndex + i];
                return byteCount;
            }
            public override int GetMaxByteCount(int charCount) => charCount;
            public override int GetMaxCharCount(int byteCount) => byteCount;
        }

        /// <summary>Decodes RFC 2047 encoded-words; returns the input unchanged when it contains none.</summary>
        public static string DecodeHeaderValue(string value)
        {
            if (string.IsNullOrEmpty(value) || value.IndexOf("=?", StringComparison.Ordinal) < 0) return value;
            var sb = new StringBuilder();
            var i = 0;
            var lastWasEncoded = false;
            while (i < value.Length)
            {
                var start = value.IndexOf("=?", i, StringComparison.Ordinal);
                if (start < 0)
                {
                    sb.Append(value.Substring(i));
                    break;
                }
                var q1 = value.IndexOf('?', start + 2);
                var q2 = q1 < 0 ? -1 : value.IndexOf('?', q1 + 1);
                var end = q2 < 0 ? -1 : value.IndexOf("?=", q2 + 1, StringComparison.Ordinal);
                if (q1 < 0 || q2 < 0 || end < 0)
                {
                    sb.Append(value.Substring(i));
                    break;
                }
                var between = value.Substring(i, start - i);
                if (!(lastWasEncoded && string.IsNullOrWhiteSpace(between))) sb.Append(between);
                var charset = value.Substring(start + 2, q1 - start - 2);
                var star = charset.IndexOf('*');
                if (star >= 0) charset = charset.Substring(0, star);
                var mode = value.Substring(q1 + 1, q2 - q1 - 1).ToUpperInvariant();
                var payload = value.Substring(q2 + 1, end - q2 - 1);
                byte[] bytes;
                if (mode == "B") bytes = DecodeBase64Lenient(payload);
                else if (mode == "Q") bytes = DecodeQuotedPrintable(payload, true);
                else bytes = Encoding.UTF8.GetBytes(payload);
                sb.Append(DecodeCharset(bytes, charset));
                lastWasEncoded = true;
                i = end + 2;
            }
            return sb.ToString();
        }

        public static IReadOnlyList<EmailAddress> ParseAddressList(string value)
        {
            var result = new List<EmailAddress>();
            if (string.IsNullOrWhiteSpace(value)) return result;
            foreach (var item in SplitAddresses(value))
            {
                var parsed = ParseAddress(item);
                if (parsed != null) result.Add(parsed);
            }
            return result;
        }

        private static IEnumerable<string> SplitAddresses(string value)
        {
            var current = new StringBuilder();
            var inQuotes = false;
            var angle = 0;
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c == '\\' && inQuotes && i + 1 < value.Length)
                {
                    current.Append(c).Append(value[++i]);
                    continue;
                }
                if (c == '"') inQuotes = !inQuotes;
                else if (!inQuotes && c == '<') angle++;
                else if (!inQuotes && c == '>' && angle > 0) angle--;
                if ((c == ',' || c == ';') && !inQuotes && angle == 0)
                {
                    if (current.Length > 0) yield return current.ToString();
                    current.Clear();
                    continue;
                }
                current.Append(c);
            }
            if (current.ToString().Trim().Length > 0) yield return current.ToString();
        }

        private static EmailAddress ParseAddress(string item)
        {
            var text = item.Trim();
            if (text.Length == 0) return null;
            var lt = text.LastIndexOf('<');
            var gt = text.LastIndexOf('>');
            if (lt >= 0 && gt > lt)
            {
                var address = text.Substring(lt + 1, gt - lt - 1).Trim();
                var display = text.Substring(0, lt).Trim().Trim('"').Replace("\\\"", "\"").Trim();
                if (!LooksLikeAddress(address)) return new EmailAddress(string.Empty, text);
                return new EmailAddress(address, display);
            }
            // Bare address, optionally with a trailing "(comment)".
            var paren = text.IndexOf('(');
            var bare = paren > 0 ? text.Substring(0, paren).Trim() : text;
            var comment = paren > 0 ? text.Substring(paren).Trim('(', ')', ' ') : string.Empty;
            return LooksLikeAddress(bare) ? new EmailAddress(bare, comment) : new EmailAddress(string.Empty, text);
        }

        private static bool LooksLikeAddress(string address)
        {
            var at = address.LastIndexOf('@');
            if (at <= 0 || at == address.Length - 1) return false;
            if (address.IndexOf('@') != at) return false;
            foreach (var c in address)
            {
                if (char.IsWhiteSpace(c) || c == '<' || c == '>' || c == ',' || c == ';') return false;
            }
            return address.Substring(at + 1).IndexOf('.') > 0;
        }

        public static DateTimeOffset? ParseDate(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var v = value.Trim();
            var paren = v.IndexOf('(');
            if (paren > 0) v = v.Substring(0, paren).Trim();
            var comma = v.IndexOf(',');
            if (comma >= 0 && comma < 5) v = v.Substring(comma + 1).Trim();
            v = v.Replace(" GMT", " +0000").Replace(" UT", " +0000").Replace(" UTC", " +0000");
            string[] formats =
            {
                "d MMM yyyy HH:mm:ss zzz", "d MMM yyyy H:mm:ss zzz", "d MMM yyyy HH:mm zzz", "d MMM yy HH:mm:ss zzz",
                "dd MMM yyyy HH:mm:ss zzz",
            };
            var normalized = NormalizeZone(v);
            if (DateTimeOffset.TryParseExact(normalized, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var result)) return result;
            if (DateTimeOffset.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out result)) return result;
            return null;
        }

        private static string NormalizeZone(string v)
        {
            // "+0000" → "+00:00" for the zzz specifier.
            var space = v.LastIndexOf(' ');
            if (space < 0) return v;
            var zone = v.Substring(space + 1);
            if (zone.Length == 5 && (zone[0] == '+' || zone[0] == '-') && zone.Skip(1).All(char.IsDigit))
            {
                return v.Substring(0, space + 1) + zone.Substring(0, 3) + ":" + zone.Substring(3);
            }
            return v;
        }

        private static EmailMessage Build(HeaderCollection headers, PartCollector collector)
        {
            var from = ParseAddressList(DecodeHeaderValue(headers.GetFirst("From"))).FirstOrDefault();
            if (from == null)
            {
                var rawFrom = DecodeHeaderValue(headers.GetFirst("From"));
                from = new EmailAddress(string.Empty, rawFrom ?? string.Empty);
            }
            return new EmailMessage
            {
                Headers = headers,
                Subject = DecodeHeaderValue(headers.GetFirst("Subject")) ?? string.Empty,
                From = from,
                ReplyTo = ParseAddressList(DecodeHeaderValue(headers.GetFirst("Reply-To"))),
                To = ParseAddressList(DecodeHeaderValue(headers.GetFirst("To"))),
                InternetMessageId = (headers.GetFirst("Message-ID") ?? string.Empty).Trim(),
                Date = ParseDate(headers.GetFirst("Date")),
                TextBody = collector.Text.ToString(),
                HtmlBody = collector.Html.ToString(),
                Attachments = collector.Attachments.ToArray(),
            };
        }

        private static string Truncate(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Length > MaxBodyChars ? value.Substring(0, MaxBodyChars) : value;
        }

        /// <summary>A parsed structured header such as Content-Type: media type plus parameters.</summary>
        private sealed class ContentField
        {
            private readonly Dictionary<string, string> _parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            public string MediaType { get; private set; } = string.Empty;

            public string GetParameter(string name) => _parameters.TryGetValue(name, out var v) ? v : null;

            public static ContentField Parse(string value)
            {
                var field = new ContentField();
                if (string.IsNullOrWhiteSpace(value)) return field;
                var segments = SplitParameters(value);
                field.MediaType = segments.Count > 0 ? segments[0].Trim().ToLowerInvariant() : string.Empty;
                var continuations = new SortedDictionary<string, SortedDictionary<int, string>>(StringComparer.OrdinalIgnoreCase);
                foreach (var segment in segments.Skip(1))
                {
                    var eq = segment.IndexOf('=');
                    if (eq <= 0) continue;
                    var key = segment.Substring(0, eq).Trim();
                    var val = segment.Substring(eq + 1).Trim();
                    if (val.Length >= 2 && val[0] == '"' && val[val.Length - 1] == '"') val = val.Substring(1, val.Length - 2).Replace("\\\"", "\"");
                    var star = key.IndexOf('*');
                    if (star > 0)
                    {
                        // RFC 2231: name*=charset''value or name*0*=...
                        var baseName = key.Substring(0, star);
                        var rest = key.Substring(star + 1).TrimEnd('*');
                        var index = int.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
                        if (!continuations.TryGetValue(baseName, out var parts)) continuations[baseName] = parts = new SortedDictionary<int, string>();
                        parts[index] = val;
                        continue;
                    }
                    field._parameters[key] = val;
                }
                foreach (var kv in continuations)
                {
                    var joined = string.Concat(kv.Value.Values);
                    field._parameters[kv.Key] = DecodeRfc2231(joined);
                }
                return field;
            }

            private static string DecodeRfc2231(string value)
            {
                var first = value.IndexOf('\'');
                var second = first < 0 ? -1 : value.IndexOf('\'', first + 1);
                if (first < 0 || second < 0) return value;
                var charset = value.Substring(0, first);
                var encoded = value.Substring(second + 1);
                var bytes = new List<byte>();
                for (var i = 0; i < encoded.Length; i++)
                {
                    if (encoded[i] == '%' && i + 2 < encoded.Length && IsHex(encoded[i + 1]) && IsHex(encoded[i + 2]))
                    {
                        bytes.Add((byte)Convert.ToInt32(encoded.Substring(i + 1, 2), 16));
                        i += 2;
                    }
                    else
                    {
                        bytes.AddRange(Encoding.UTF8.GetBytes(encoded[i].ToString()));
                    }
                }
                return DecodeCharset(bytes.ToArray(), charset);
            }

            private static List<string> SplitParameters(string value)
            {
                var list = new List<string>();
                var sb = new StringBuilder();
                var inQuotes = false;
                foreach (var c in value)
                {
                    if (c == '"') inQuotes = !inQuotes;
                    if (c == ';' && !inQuotes)
                    {
                        list.Add(sb.ToString());
                        sb.Clear();
                        continue;
                    }
                    sb.Append(c);
                }
                list.Add(sb.ToString());
                return list;
            }
        }
    }
}
