using System;
using System.Linq;
using SpamFilter.Core.Mime;
using Xunit;

namespace SpamFilter.Tests.Unit
{
    public class MimeParserTests
    {
        [Fact]
        public void DecodesEncodedWordsInSubjectAndDisplayName()
        {
            var m = MimeMessageParser.Parse("From: =?utf-8?Q?J=C3=BCrgen_M=C3=BCller?= <jm@example.de>\nSubject: =?utf-8?B?R3LDvMOfZQ==?= =?utf-8?Q?_aus_Berlin?=\n\nbody");
            Assert.Equal("Jürgen Müller", m.From.DisplayName);
            Assert.Equal("jm@example.de", m.From.Address);
            Assert.Equal("Grüße aus Berlin", m.Subject);
        }

        [Fact]
        public void UnfoldsHeadersAndKeepsOrder()
        {
            var headers = MimeMessageParser.ParseHeaders("Received: from a\n\tby b; date\nReceived: from c\n  by d\nSubject: x");
            Assert.Equal(3, headers.Count);
            Assert.Equal("from a by b; date", headers[0].Value);
            Assert.Equal(new[] { "from a by b; date", "from c by d" }, headers.GetAll("received"));
        }

        [Fact]
        public void DecodesQuotedPrintableAndBase64BodiesWithCharset()
        {
            var raw = "Content-Type: multipart/alternative; boundary=b\n\n--b\nContent-Type: text/plain; charset=iso-8859-1\nContent-Transfer-Encoding: quoted-printable\n\nGr=FC=DFe, soft=\nbreak\n--b\nContent-Type: text/html; charset=utf-8\nContent-Transfer-Encoding: base64\n\nPHA+SGFsbG88L3A+\n--b--\n";
            var m = MimeMessageParser.Parse(raw);
            Assert.Equal("Grüße, softbreak", m.TextBody.Trim());
            Assert.Equal("<p>Hallo</p>", m.HtmlBody.Trim());
        }

        [Fact]
        public void ReadsNestedMultipartsAndRfc2231FileNames()
        {
            var raw = "Content-Type: multipart/mixed; boundary=\"outer\"\n\n--outer\nContent-Type: multipart/alternative; boundary=\"inner\"\n\n--inner\nContent-Type: text/plain\n\nplain\n--inner--\n--outer\nContent-Type: application/pdf\nContent-Disposition: attachment; filename*=utf-8''Rechnung%20M%C3%A4rz.pdf\nContent-Transfer-Encoding: base64\n\nJVBERi0xLjQ=\n--outer--\n";
            var m = MimeMessageParser.Parse(raw);
            Assert.Equal("plain", m.TextBody.Trim());
            var a = Assert.Single(m.Attachments);
            Assert.Equal("Rechnung März.pdf", a.FileName);
            Assert.Equal("application/pdf", a.ContentType);
            Assert.Equal(8, a.Size);
            Assert.Equal("pdf", a.Extension);
        }

        [Fact]
        public void ParsesAddressListsWithQuotedCommas()
        {
            var list = MimeMessageParser.ParseAddressList("\"Doe, Jane\" <jane@example.com>, bob@example.org (Bob), broken");
            Assert.Equal(new[] { "jane@example.com", "bob@example.org", "" }, list.Select(a => a.Address));
            Assert.Equal("Doe, Jane", list[0].DisplayName);
        }

        [Theory]
        [InlineData("Mon, 16 Nov 2026 09:14:02 +0000", 2026, 11, 16, 9)]
        [InlineData("16 Nov 2026 09:14:02 -0500 (EST)", 2026, 11, 16, 14)]
        [InlineData("Tue, 1 Dec 2026 7:05:00 GMT", 2026, 12, 1, 7)]
        public void ParsesRfc5322Dates(string value, int y, int mo, int d, int utcHour)
        {
            var date = MimeMessageParser.ParseDate(value);
            Assert.NotNull(date);
            Assert.Equal(new DateTime(y, mo, d), date.Value.UtcDateTime.Date);
            Assert.Equal(utcHour, date.Value.UtcDateTime.Hour);
        }

        [Theory]
        [InlineData("")]
        [InlineData("no headers at all")]
        [InlineData("Content-Type: multipart/mixed\n\n--x\n")]
        [InlineData("Subject: =?bogus-charset?Q?abc?=\nContent-Transfer-Encoding: base64\n\n****")]
        [InlineData("From: <<<>>>\nContent-Type: text/plain; charset=\"unknown-8bit\"\n\n\u0000\u0001binary")]
        public void NeverThrowsOnMalformedInput(string raw)
        {
            var m = MimeMessageParser.Parse(raw);
            Assert.NotNull(m);
            Assert.NotNull(m.Headers);
        }

        [Fact]
        public void FromPartsPrefersOutlookSenderAndReadsHeaderFields()
        {
            var m = MimeMessageParser.FromParts("Reply-To: other@elsewhere.example\nMessage-ID: <x@y>\nFrom: \"Shown\" <shown@example.com>", "Subj",
                new SpamFilter.Core.Model.EmailAddress("real@example.com"), "text", "<b>html</b>", null, null, null);
            Assert.Equal("real@example.com", m.From.Address);
            Assert.Equal("Shown", m.From.DisplayName);
            Assert.Equal("other@elsewhere.example", m.ReplyTo.Single().Address);
            Assert.Equal("<x@y>", m.InternetMessageId);
        }
    }
}
