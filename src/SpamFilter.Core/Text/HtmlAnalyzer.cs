using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SpamFilter.Core.Text
{
    public sealed class HtmlLink
    {
        public HtmlLink(string href, string text)
        {
            Href = href ?? string.Empty;
            Text = text ?? string.Empty;
        }

        public string Href { get; }

        public string Text { get; }
    }

    public sealed class HtmlInfo
    {
        public static readonly HtmlInfo Empty = new HtmlInfo();

        public string VisibleText { get; internal set; } = string.Empty;

        public string HiddenText { get; internal set; } = string.Empty;

        public List<HtmlLink> Links { get; } = new List<HtmlLink>();

        public int RemoteImageCount { get; internal set; }

        public int TrackingPixelCount { get; internal set; }

        public int ImageCount { get; internal set; }

        /// <summary>Numeric character references that encode plain ASCII letters/digits (a classic filter-evasion trick).</summary>
        public int NumericEntityAlphanumericCount { get; internal set; }

        public int FormCount { get; internal set; }

        public bool HasScript { get; internal set; }
    }

    /// <summary>
    /// Single-pass, non-validating HTML scanner. It only reads markup as text: no scripts are executed, no styles or
    /// images are loaded and no URLs are resolved (REQ-20).
    /// </summary>
    public static class HtmlAnalyzer
    {
        private static readonly HashSet<string> VoidElements = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr",
        };

        private static readonly HashSet<string> BlockElements = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "p", "div", "br", "tr", "td", "th", "li", "ul", "ol", "table", "h1", "h2", "h3", "h4", "h5", "h6", "section", "article",
            "header", "footer", "blockquote", "hr", "title", "center",
        };

        private static readonly Regex AttributeRegex = new Regex(@"([a-zA-Z_:][-a-zA-Z0-9_:.]*)\s*(?:=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'>]+)))?",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex HiddenStyle = new Regex(
            @"display\s*:\s*none|visibility\s*:\s*hidden|font-size\s*:\s*0(?:\.0+)?(?:px|pt|em|rem|%)?\s*(?:;|$|!)|opacity\s*:\s*0(?:\.0+)?\s*(?:;|$|!)|max-height\s*:\s*0(?:px)?\s*(?:;|$|!)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Dictionary<string, string> NamedEntities = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["amp"] = "&", ["lt"] = "<", ["gt"] = ">", ["quot"] = "\"", ["apos"] = "'", ["nbsp"] = " ", ["copy"] = "©", ["reg"] = "®",
            ["trade"] = "™", ["euro"] = "€", ["pound"] = "£", ["yen"] = "¥", ["cent"] = "¢", ["hellip"] = "…", ["mdash"] = "—",
            ["ndash"] = "–", ["rsquo"] = "’", ["lsquo"] = "‘", ["rdquo"] = "”", ["ldquo"] = "“", ["bull"] = "•", ["middot"] = "·",
            ["zwnj"] = "‌", ["zwj"] = "‍", ["shy"] = "­", ["auml"] = "ä", ["ouml"] = "ö", ["uuml"] = "ü",
            ["Auml"] = "Ä", ["Ouml"] = "Ö", ["Uuml"] = "Ü", ["szlig"] = "ß", ["eacute"] = "é", ["egrave"] = "è", ["agrave"] = "à",
            ["ccedil"] = "ç", ["deg"] = "°", ["times"] = "×", ["laquo"] = "«", ["raquo"] = "»", ["thinsp"] = " ", ["ensp"] = " ", ["emsp"] = " ",
        };

        private sealed class OpenElement
        {
            public string Name;
            public bool Hidden;
            public bool IsLink;
        }

        public static HtmlInfo Analyze(string html)
        {
            if (string.IsNullOrWhiteSpace(html)) return HtmlInfo.Empty;
            var info = new HtmlInfo();
            var visible = new StringBuilder();
            var hidden = new StringBuilder();
            var stack = new List<OpenElement>();
            StringBuilder linkText = null;
            string linkHref = null;
            var numericAlnum = 0;
            var i = 0;
            var length = html.Length;

            while (i < length)
            {
                var c = html[i];
                if (c == '<')
                {
                    if (string.CompareOrdinal(html, i, "<!--", 0, 4) == 0)
                    {
                        var endComment = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                        i = endComment < 0 ? length : endComment + 3;
                        continue;
                    }
                    var close = html.IndexOf('>', i + 1);
                    if (close < 0)
                    {
                        break;
                    }
                    var tagContent = html.Substring(i + 1, close - i - 1);
                    i = close + 1;
                    if (tagContent.Length == 0 || tagContent[0] == '!' || tagContent[0] == '?') continue;

                    var isEnd = tagContent[0] == '/';
                    var nameStart = isEnd ? 1 : 0;
                    var nameEnd = nameStart;
                    while (nameEnd < tagContent.Length && (char.IsLetterOrDigit(tagContent[nameEnd]) || tagContent[nameEnd] == '-' || tagContent[nameEnd] == ':')) nameEnd++;
                    var name = tagContent.Substring(nameStart, nameEnd - nameStart).ToLowerInvariant();
                    if (name.Length == 0) continue;

                    if (isEnd)
                    {
                        if (BlockElements.Contains(name)) AppendSpace(IsHidden(stack) ? hidden : visible, '\n');
                        for (var s = stack.Count - 1; s >= 0; s--)
                        {
                            if (stack[s].Name != name) continue;
                            if (stack[s].IsLink && linkText != null)
                            {
                                info.Links.Add(new HtmlLink(linkHref, Collapse(linkText.ToString())));
                                linkText = null;
                                linkHref = null;
                            }
                            stack.RemoveRange(s, stack.Count - s);
                            break;
                        }
                        continue;
                    }

                    var attributes = ParseAttributes(tagContent.Substring(nameEnd));
                    if (name == "script" || name == "style" || name == "noscript")
                    {
                        if (name == "script") info.HasScript = true;
                        var endTag = html.IndexOf("</" + name, i, StringComparison.OrdinalIgnoreCase);
                        if (endTag < 0)
                        {
                            i = length;
                        }
                        else
                        {
                            var endClose = html.IndexOf('>', endTag);
                            i = endClose < 0 ? length : endClose + 1;
                        }
                        continue;
                    }
                    if (name == "form") info.FormCount++;
                    if (name == "img")
                    {
                        info.ImageCount++;
                        attributes.TryGetValue("src", out var src);
                        if (src != null && (src.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || src.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || src.StartsWith("//", StringComparison.Ordinal)))
                        {
                            info.RemoteImageCount++;
                            if (IsTiny(attributes, "width") && IsTiny(attributes, "height")) info.TrackingPixelCount++;
                        }
                        if (attributes.TryGetValue("alt", out var alt) && !string.IsNullOrWhiteSpace(alt))
                        {
                            AppendSpace(IsHidden(stack) ? hidden : visible, ' ');
                        }
                        continue;
                    }
                    if (BlockElements.Contains(name)) AppendSpace(IsHidden(stack) ? hidden : visible, '\n');
                    if (VoidElements.Contains(name) || tagContent.EndsWith("/", StringComparison.Ordinal)) continue;

                    attributes.TryGetValue("style", out var style);
                    var elementHidden = attributes.ContainsKey("hidden") || (style != null && HiddenStyle.IsMatch(style + ";"));
                    var element = new OpenElement { Name = name, Hidden = elementHidden };
                    if (name == "a" && attributes.TryGetValue("href", out var href))
                    {
                        if (linkText != null) info.Links.Add(new HtmlLink(linkHref, Collapse(linkText.ToString())));
                        element.IsLink = true;
                        linkHref = DecodeEntities(href, out _);
                        linkText = new StringBuilder();
                    }
                    stack.Add(element);
                    continue;
                }

                var nextTag = html.IndexOf('<', i);
                var segmentEnd = nextTag < 0 ? length : nextTag;
                var raw = html.Substring(i, segmentEnd - i);
                i = segmentEnd;
                var decoded = DecodeEntities(raw, out var alnumRefs);
                numericAlnum += alnumRefs;
                if (IsHidden(stack))
                {
                    hidden.Append(decoded);
                }
                else
                {
                    visible.Append(decoded);
                }
                linkText?.Append(decoded);
            }
            if (linkText != null) info.Links.Add(new HtmlLink(linkHref, Collapse(linkText.ToString())));

            info.VisibleText = Collapse(visible.ToString());
            info.HiddenText = Collapse(hidden.ToString());
            info.NumericEntityAlphanumericCount = numericAlnum;
            return info;
        }

        private static bool IsTiny(Dictionary<string, string> attributes, string name)
        {
            if (!attributes.TryGetValue(name, out var value)) return false;
            var digits = value.Trim().TrimEnd('x', 'p', 'X', 'P');
            return int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n <= 2;
        }

        private static bool IsHidden(List<OpenElement> stack)
        {
            foreach (var e in stack)
            {
                if (e.Hidden) return true;
            }
            return false;
        }

        private static void AppendSpace(StringBuilder sb, char c)
        {
            if (sb.Length > 0 && !char.IsWhiteSpace(sb[sb.Length - 1])) sb.Append(c);
        }

        private static Dictionary<string, string> ParseAttributes(string text)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in AttributeRegex.Matches(text))
            {
                var name = m.Groups[1].Value;
                var value = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Success ? m.Groups[4].Value : string.Empty;
                if (!result.ContainsKey(name)) result[name] = value;
            }
            return result;
        }

        private static string Collapse(string text)
        {
            var sb = new StringBuilder(text.Length);
            var lastSpace = false;
            foreach (var ch in text)
            {
                var isSpace = char.IsWhiteSpace(ch) || ch == ' ';
                if (isSpace)
                {
                    if (!lastSpace && sb.Length > 0) sb.Append(ch == '\n' ? '\n' : ' ');
                    lastSpace = true;
                    continue;
                }
                sb.Append(ch);
                lastSpace = false;
            }
            return sb.ToString().Trim();
        }

        public static string DecodeEntities(string text, out int numericAlphanumericCount)
        {
            numericAlphanumericCount = 0;
            if (string.IsNullOrEmpty(text) || text.IndexOf('&') < 0) return text ?? string.Empty;
            var sb = new StringBuilder(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c != '&')
                {
                    sb.Append(c);
                    continue;
                }
                var semi = text.IndexOf(';', i + 1);
                if (semi < 0 || semi - i > 12)
                {
                    sb.Append(c);
                    continue;
                }
                var entity = text.Substring(i + 1, semi - i - 1);
                if (entity.Length > 1 && entity[0] == '#')
                {
                    int code;
                    var ok = entity[1] == 'x' || entity[1] == 'X'
                        ? int.TryParse(entity.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code)
                        : int.TryParse(entity.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out code);
                    if (ok && code > 0 && code <= 0x10FFFF && (code < 0xD800 || code > 0xDFFF))
                    {
                        if (code < 128 && char.IsLetterOrDigit((char)code)) numericAlphanumericCount++;
                        sb.Append(char.ConvertFromUtf32(code));
                        i = semi;
                        continue;
                    }
                }
                else if (NamedEntities.TryGetValue(entity, out var replacement))
                {
                    sb.Append(replacement);
                    i = semi;
                    continue;
                }
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
