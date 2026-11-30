using System;
using System.Globalization;
using SpamFilter.Core.Model;
using SpamFilter.Core.Text;

namespace SpamFilter.Core
{
    /// <summary>
    /// Stable identity of a message within one account. IMAP moves and re-synchronisation change Outlook's EntryID, so the
    /// key is derived from the Internet Message-ID (or a content fingerprint when absent) and the owning store.
    /// Keys are hashed so the database never contains message identifiers in clear text.
    /// </summary>
    public static class MessageKey
    {
        public static string Compute(EmailMessage message, string storeId)
        {
            if (message == null) throw new ArgumentNullException(nameof(message));
            return Compute(message.InternetMessageId, storeId, () => Fingerprint(message));
        }

        public static string FromMessageId(string internetMessageId, string storeId) =>
            Compute(internetMessageId, storeId, () => throw new ArgumentException("A Message-ID is required.", nameof(internetMessageId)));

        private static string Compute(string internetMessageId, string storeId, Func<string> fingerprint)
        {
            var store = storeId ?? string.Empty;
            var mid = NormalizeMessageId(internetMessageId);
            if (mid.Length > 0)
            {
                return "m" + Hashing.Sha256Hex(store + "\n" + mid, 20);
            }
            return "f" + Hashing.Sha256Hex(store + "\n" + fingerprint(), 20);
        }

        public static string NormalizeMessageId(string internetMessageId)
        {
            if (string.IsNullOrWhiteSpace(internetMessageId)) return string.Empty;
            var mid = internetMessageId.Trim();
            if (mid.StartsWith("<", StringComparison.Ordinal)) mid = mid.Substring(1);
            if (mid.EndsWith(">", StringComparison.Ordinal)) mid = mid.Substring(0, mid.Length - 1);
            return mid.Trim().ToLowerInvariant();
        }

        private static string Fingerprint(EmailMessage m)
        {
            var date = m.Date.HasValue ? m.Date.Value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture) : string.Empty;
            var textLength = (m.TextBody ?? string.Empty).Trim().Length.ToString(CultureInfo.InvariantCulture);
            return string.Join("\n", (m.From?.Address ?? string.Empty).ToLowerInvariant(), m.Subject ?? string.Empty, date, textLength);
        }
    }
}
