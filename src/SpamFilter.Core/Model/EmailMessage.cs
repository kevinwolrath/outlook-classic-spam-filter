using System;
using System.Collections.Generic;

namespace SpamFilter.Core.Model
{
    /// <summary>
    /// Immutable snapshot of the classification-relevant parts of a message. Produced on the Outlook thread (or by the MIME
    /// parser) and then handed to background classification. Contains no attachment content and no live COM objects.
    /// </summary>
    public sealed class EmailMessage
    {
        private static readonly IReadOnlyList<EmailAddress> NoAddresses = Array.Empty<EmailAddress>();
        private static readonly IReadOnlyList<AttachmentInfo> NoAttachments = Array.Empty<AttachmentInfo>();

        public string InternetMessageId { get; init; } = string.Empty;

        public string Subject { get; init; } = string.Empty;

        public EmailAddress From { get; init; } = new EmailAddress(string.Empty);

        public IReadOnlyList<EmailAddress> ReplyTo { get; init; } = NoAddresses;

        public IReadOnlyList<EmailAddress> To { get; init; } = NoAddresses;

        public DateTimeOffset? Date { get; init; }

        public HeaderCollection Headers { get; init; } = HeaderCollection.Empty;

        public string TextBody { get; init; } = string.Empty;

        public string HtmlBody { get; init; } = string.Empty;

        public IReadOnlyList<AttachmentInfo> Attachments { get; init; } = NoAttachments;

        public override string ToString() => "[" + (From?.Address ?? string.Empty) + "] " + Subject;
    }
}
