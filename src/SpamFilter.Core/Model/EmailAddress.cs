using System;

namespace SpamFilter.Core.Model
{
    /// <summary>An RFC 5322 mailbox. Address may be empty when the source header was malformed.</summary>
    public sealed class EmailAddress
    {
        public EmailAddress(string address, string displayName = null)
        {
            Address = (address ?? string.Empty).Trim();
            DisplayName = (displayName ?? string.Empty).Trim();
        }

        public string Address { get; }

        public string DisplayName { get; }

        public string LocalPart
        {
            get
            {
                var at = Address.LastIndexOf('@');
                return at > 0 ? Address.Substring(0, at) : Address;
            }
        }

        /// <summary>Lower-case domain part, or empty.</summary>
        public string Domain
        {
            get
            {
                var at = Address.LastIndexOf('@');
                return at >= 0 && at < Address.Length - 1 ? Address.Substring(at + 1).Trim().TrimEnd('.').ToLowerInvariant() : string.Empty;
            }
        }

        public bool IsValid => Address.IndexOf('@') > 0 && Domain.Length > 0;

        public override string ToString() => DisplayName.Length > 0 ? DisplayName + " <" + Address + ">" : Address;

        public override bool Equals(object obj) => obj is EmailAddress other && string.Equals(Address, other.Address, StringComparison.OrdinalIgnoreCase);

        public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Address);
    }
}
