using System;
using System.Globalization;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace SpamFilter.Outlook.IntegrationTests.Support
{
    /// <summary>
    /// Test-only IMAP client that delivers fixture messages into the test mailbox with APPEND (the add-in itself never
    /// talks to the mail server). Each delivery gets a fresh Message-ID so tests are repeatable.
    /// Variables: SPAMFILTER_IT_IMAP_HOST, SPAMFILTER_IT_IMAP_PORT (993), SPAMFILTER_IT_IMAP_USER, SPAMFILTER_IT_IMAP_PASSWORD.
    /// </summary>
    public sealed class ImapTestMailbox
    {
        private readonly string _host;
        private readonly int _port;
        private readonly string _user;
        private readonly string _password;

        private ImapTestMailbox(string host, int port, string user, string password)
        {
            _host = host;
            _port = port;
            _user = user;
            _password = password;
        }

        public static ImapTestMailbox FromEnvironment()
        {
            var port = int.TryParse(Environment.GetEnvironmentVariable("SPAMFILTER_IT_IMAP_PORT"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? p : 993;
            return new ImapTestMailbox(Env.Require("SPAMFILTER_IT_IMAP_HOST"), port, Env.Require("SPAMFILTER_IT_IMAP_USER"), Env.Require("SPAMFILTER_IT_IMAP_PASSWORD"));
        }

        /// <summary>Appends a fixture to INBOX and returns its new Message-ID (with angle brackets).</summary>
        public string AppendFixture(string fixture)
        {
            var raw = File.ReadAllText(Paths.Fixture(fixture), Encoding.UTF8).Replace("\r\n", "\n");
            var messageId = "<it-" + Guid.NewGuid().ToString("N") + "@spamfilter-tests.invalid>";
            var regex = new Regex(@"^Message-ID:.*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            raw = regex.IsMatch(raw) ? regex.Replace(raw, "Message-ID: " + messageId, 1) : "Message-ID: " + messageId + "\n" + raw;
            raw = Regex.Replace(raw, @"^Date:.*$", "Date: " + Rfc5322Now(), RegexOptions.Multiline);
            var bytes = Encoding.UTF8.GetBytes(raw.Replace("\n", "\r\n"));

            using (var client = new TcpClient(_host, _port))
            using (var ssl = new SslStream(client.GetStream(), false))
            {
                ssl.AuthenticateAsClient(_host);
                var reader = new StreamReader(ssl, Encoding.ASCII);
                Expect(reader, "*");
                Send(ssl, "a1 LOGIN " + Quote(_user) + " " + Quote(_password) + "\r\n");
                ExpectTagged(reader, "a1");
                Send(ssl, "a2 APPEND INBOX {" + bytes.Length.ToString(CultureInfo.InvariantCulture) + "}\r\n");
                Expect(reader, "+");
                ssl.Write(bytes, 0, bytes.Length);
                Send(ssl, "\r\n");
                ExpectTagged(reader, "a2");
                Send(ssl, "a3 LOGOUT\r\n");
            }
            return messageId;
        }

        private static string Rfc5322Now()
        {
            var now = DateTimeOffset.Now;
            var offset = now.Offset;
            var sign = offset < TimeSpan.Zero ? "-" : "+";
            offset = offset.Duration();
            return now.ToString("ddd, dd MMM yyyy HH:mm:ss ", CultureInfo.InvariantCulture) + sign + offset.Hours.ToString("00", CultureInfo.InvariantCulture) + offset.Minutes.ToString("00", CultureInfo.InvariantCulture);
        }

        private static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        private static void Send(Stream stream, string text)
        {
            var b = Encoding.UTF8.GetBytes(text);
            stream.Write(b, 0, b.Length);
            stream.Flush();
        }

        private static void Expect(StreamReader reader, string prefix)
        {
            var line = reader.ReadLine() ?? string.Empty;
            if (!line.StartsWith(prefix, StringComparison.Ordinal)) throw new IOException("Unexpected IMAP response: " + line);
        }

        private static void ExpectTagged(StreamReader reader, string tag)
        {
            while (true)
            {
                var line = reader.ReadLine() ?? throw new IOException("IMAP connection closed.");
                if (!line.StartsWith(tag + " ", StringComparison.Ordinal)) continue;
                if (!line.StartsWith(tag + " OK", StringComparison.OrdinalIgnoreCase)) throw new IOException("IMAP command failed: " + line);
                return;
            }
        }
    }

    internal static class Paths
    {
        public static string Fixture(string relative)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "SpamFilter.sln"))) dir = dir.Parent;
            if (dir == null) throw new InvalidOperationException("Repository root not found.");
            return Path.Combine(dir.FullName, "tests", "Fixtures", relative.Replace('/', Path.DirectorySeparatorChar));
        }
    }
}
