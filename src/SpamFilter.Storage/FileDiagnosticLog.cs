using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SpamFilter.Core;
using SpamFilter.Core.Processing;

namespace SpamFilter.Storage
{
    /// <summary>
    /// Local diagnostic log (daily files, 14-day retention). Callers only pass event names, redacted identifiers and
    /// exception type names; this class additionally strips anything that looks like an e-mail address.
    /// </summary>
    public sealed class FileDiagnosticLog : IDiagnosticLog
    {
        private readonly string _directory;
        private readonly Func<DiagnosticLevel> _level;
        private readonly object _gate = new object();
        private DateTime _lastCleanup = DateTime.MinValue;

        public FileDiagnosticLog(string directory, Func<DiagnosticLevel> level)
        {
            _directory = directory ?? throw new ArgumentNullException(nameof(directory));
            _level = level ?? (() => DiagnosticLevel.Error);
        }

        public string Directory => _directory;

        public void Write(DiagnosticLevel level, string eventName, string detail)
        {
            try
            {
                if (level == DiagnosticLevel.Off || level > _level()) return;
                var now = DateTime.UtcNow;
                var line = new StringBuilder()
                    .Append(now.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture))
                    .Append(" [").Append(level).Append("] ")
                    .Append(Sanitize(eventName))
                    .Append(' ')
                    .Append(Sanitize(detail))
                    .AppendLine()
                    .ToString();
                lock (_gate)
                {
                    System.IO.Directory.CreateDirectory(_directory);
                    File.AppendAllText(Path.Combine(_directory, "spamfilter-" + now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log"), line, Encoding.UTF8);
                    if ((now - _lastCleanup).TotalHours >= 12)
                    {
                        _lastCleanup = now;
                        foreach (var old in System.IO.Directory.GetFiles(_directory, "spamfilter-*.log").Where(f => File.GetLastWriteTimeUtc(f) < now.AddDays(-14)))
                        {
                            File.Delete(old);
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Logging must never affect mail processing.
            }
        }

        internal static string Sanitize(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var cleaned = System.Text.RegularExpressions.Regex.Replace(value, @"[^\s@<>""]+@[^\s@<>""]+", "<address>");
            cleaned = cleaned.Replace('\r', ' ').Replace('\n', ' ');
            return cleaned.Length > 500 ? cleaned.Substring(0, 500) : cleaned;
        }
    }
}
