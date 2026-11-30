using System;
using System.IO;

namespace SpamFilter.Core.Model
{
    /// <summary>
    /// Metadata of an attachment. Deliberately carries no content: the classifier only ever sees the declared name,
    /// content type and size, so attachments can never be opened or executed by the engine (REQ-20).
    /// </summary>
    public sealed class AttachmentInfo
    {
        public AttachmentInfo(string fileName, string contentType, long size)
        {
            FileName = fileName ?? string.Empty;
            ContentType = (contentType ?? string.Empty).Trim().ToLowerInvariant();
            Size = Math.Max(0, size);
        }

        public string FileName { get; }

        public string ContentType { get; }

        public long Size { get; }

        /// <summary>Final extension in lower case without the dot (".PDF.exe" → "exe").</summary>
        public string Extension
        {
            get
            {
                var name = FileName.Trim().TrimEnd('.', ' ');
                var dot = name.LastIndexOf('.');
                return dot >= 0 && dot < name.Length - 1 ? name.Substring(dot + 1).ToLowerInvariant() : string.Empty;
            }
        }

        public override string ToString() => FileName;
    }
}
