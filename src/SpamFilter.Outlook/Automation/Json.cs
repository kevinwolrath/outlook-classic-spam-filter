using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SpamFilter.Outlook.Automation
{
    /// <summary>Minimal JSON writer for the automation interface (no external dependency).</summary>
    internal static class Json
    {
        public static string Object(IEnumerable<KeyValuePair<string, object>> members) =>
            "{" + string.Join(",", members.Select(m => Quote(m.Key) + ":" + Value(m.Value))) + "}";

        public static string Value(object value)
        {
            switch (value)
            {
                case null:
                    return "null";
                case bool b:
                    return b ? "true" : "false";
                case int i:
                    return i.ToString(CultureInfo.InvariantCulture);
                case long l:
                    return l.ToString(CultureInfo.InvariantCulture);
                case double d:
                    return d.ToString("R", CultureInfo.InvariantCulture);
                case string s:
                    return Quote(s);
                case IEnumerable<string> list:
                    return "[" + string.Join(",", list.Select(Quote)) + "]";
                default:
                    return Quote(value.ToString());
            }
        }

        public static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (var c in s ?? string.Empty)
            {
                switch (c)
                {
                    case '"':
                        sb.Append("\\\"");
                        break;
                    case '\\':
                        sb.Append("\\\\");
                        break;
                    case '\n':
                        sb.Append("\\n");
                        break;
                    case '\r':
                        sb.Append("\\r");
                        break;
                    case '\t':
                        sb.Append("\\t");
                        break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }
    }
}
