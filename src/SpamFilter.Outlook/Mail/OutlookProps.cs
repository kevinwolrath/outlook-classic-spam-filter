namespace SpamFilter.Outlook.Mail
{
    /// <summary>MAPI property tags read through PropertyAccessor (read-only access, no content download beyond Outlook's own sync).</summary>
    internal static class OutlookProps
    {
        public const string TransportHeaders = "http://schemas.microsoft.com/mapi/proptag/0x007D001F";
        public const string InternetMessageId = "http://schemas.microsoft.com/mapi/proptag/0x1035001F";
        public const string AttachMimeTag = "http://schemas.microsoft.com/mapi/proptag/0x370E001F";
        public const string SenderSmtpAddress = "http://schemas.microsoft.com/mapi/proptag/0x5D01001F";
        public const string ReviewCategory = "Spam Filter: Review";
    }
}
