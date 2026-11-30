using SpamFilter.Core.Text;

namespace SpamFilter.Core.Diagnostics
{
    /// <summary>Produces log-safe identifiers: diagnostic logs never contain addresses, subjects or message content.</summary>
    public static class Redact
    {
        public static string Key(string value) => string.IsNullOrEmpty(value) ? "-" : "#" + Hashing.Sha256Hex(value, 8);
    }
}
