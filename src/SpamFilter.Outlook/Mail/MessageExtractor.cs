using System;
using System.Collections.Generic;
using SpamFilter.Core;
using SpamFilter.Core.Mime;
using SpamFilter.Core.Model;
using SpamFilter.Core.Processing;
using Ol = Microsoft.Office.Interop.Outlook;

namespace SpamFilter.Outlook.Mail
{
    /// <summary>
    /// Copies the classification-relevant data out of a MailItem on the Outlook thread. Attachments are described by
    /// name, MIME type and size only; they are never saved, opened or executed. HTMLBody is read as text, so no remote
    /// images are downloaded.
    /// </summary>
    internal static class MessageExtractor
    {
        private const int MaxBodyChars = 1024 * 1024;

        public static MessageSnapshot Snapshot(Ol.MailItem mail, string accountName)
        {
            Ol.MAPIFolder parent = null;
            try
            {
                parent = mail.Parent as Ol.MAPIFolder;
                var storeId = parent?.StoreID ?? string.Empty;
                var message = Extract(mail);
                var key = MessageKey.Compute(message, storeId);
                DateTimeOffset? received = null;
                try
                {
                    received = new DateTimeOffset(mail.ReceivedTime);
                }
                catch (ArgumentException)
                {
                }
                return new MessageSnapshot(key, new MessageLocator(storeId, parent?.EntryID ?? string.Empty, mail.EntryID), accountName,
                    parent?.FolderPath ?? string.Empty, received, message);
            }
            finally
            {
                ComRelease.Release(parent);
            }
        }

        public static EmailMessage Extract(Ol.MailItem mail)
        {
            string headers = null;
            string messageId = null;
            Ol.PropertyAccessor accessor = null;
            try
            {
                accessor = mail.PropertyAccessor;
                headers = SafeGet(accessor, OutlookProps.TransportHeaders);
                messageId = SafeGet(accessor, OutlookProps.InternetMessageId);
            }
            finally
            {
                ComRelease.Release(accessor);
            }

            var senderAddress = SafeString(() => mail.SenderEmailType == "EX" ? null : mail.SenderEmailAddress) ?? string.Empty;
            var from = new EmailAddress(senderAddress, SafeString(() => mail.SenderName));
            DateTimeOffset? sent = null;
            try
            {
                sent = new DateTimeOffset(mail.SentOn);
            }
            catch (ArgumentException)
            {
            }

            return MimeMessageParser.FromParts(headers, SafeString(() => mail.Subject) ?? string.Empty, from,
                Truncate(SafeString(() => mail.Body)), Truncate(SafeString(() => mail.HTMLBody)), Attachments(mail), messageId, sent);
        }

        private static IReadOnlyList<AttachmentInfo> Attachments(Ol.MailItem mail)
        {
            var list = new List<AttachmentInfo>();
            Ol.Attachments attachments = null;
            try
            {
                attachments = mail.Attachments;
                var count = attachments.Count;
                for (var i = 1; i <= count && i <= 100; i++)
                {
                    Ol.Attachment attachment = null;
                    Ol.PropertyAccessor accessor = null;
                    try
                    {
                        attachment = attachments[i];
                        if (attachment.Type == Ol.OlAttachmentType.olOLE) continue;
                        accessor = attachment.PropertyAccessor;
                        var mime = SafeGet(accessor, OutlookProps.AttachMimeTag) ?? string.Empty;
                        list.Add(new AttachmentInfo(SafeString(() => attachment.FileName) ?? string.Empty, mime, attachment.Size));
                    }
                    catch (Exception)
                    {
                        // An unreadable attachment description is skipped; the message itself is not affected.
                    }
                    finally
                    {
                        ComRelease.Release(accessor);
                        ComRelease.Release(attachment);
                    }
                }
            }
            catch (Exception)
            {
            }
            finally
            {
                ComRelease.Release(attachments);
            }
            return list;
        }

        public static string InternetMessageId(Ol.MailItem mail)
        {
            Ol.PropertyAccessor accessor = null;
            try
            {
                accessor = mail.PropertyAccessor;
                return SafeGet(accessor, OutlookProps.InternetMessageId);
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                ComRelease.Release(accessor);
            }
        }

        private static string SafeGet(Ol.PropertyAccessor accessor, string tag)
        {
            try
            {
                return accessor.GetProperty(tag) as string;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string SafeString(Func<string> read)
        {
            try
            {
                return read();
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string Truncate(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Length > MaxBodyChars ? value.Substring(0, MaxBodyChars) : value;
        }
    }
}
