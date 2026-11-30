using System.Linq;
using SpamFilter.Core;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Mime;
using SpamFilter.Core.Text;
using Xunit;

namespace SpamFilter.Tests.Unit
{
    public class AnalysisTests
    {
        [Fact]
        public void HtmlAnalyzerSeparatesVisibleHiddenTextAndLinks()
        {
            var info = HtmlAnalyzer.Analyze("<html><head><style>p{color:red}</style><script>alert('x')</script></head><body><p>Hello &amp; welcome</p>" +
                "<div style='display: none'>secret words here</div><span style=\"font-size:0px\">tiny</span><a href=\"https://x.example/a\">Click <b>here</b></a>" +
                "<img src='http://t.example/p.gif' width='1' height='1'><!-- comment --><form action='x'></form>&#72;&#101;&#108;&#108;&#111;</body></html>");
            Assert.Contains("Hello & welcome", info.VisibleText);
            Assert.DoesNotContain("secret", info.VisibleText);
            Assert.Contains("secret words here", info.HiddenText);
            Assert.Contains("tiny", info.HiddenText);
            Assert.DoesNotContain("alert", info.VisibleText);
            Assert.True(info.HasScript);
            var link = Assert.Single(info.Links);
            Assert.Equal("https://x.example/a", link.Href);
            Assert.Equal("Click here", link.Text);
            Assert.Equal(1, info.TrackingPixelCount);
            Assert.Equal(1, info.FormCount);
            Assert.Equal(5, info.NumericEntityAlphanumericCount);
        }

        [Theory]
        [InlineData("mail.example.co.uk", "example.co.uk")]
        [InlineData("a.b.example.com", "example.com")]
        [InlineData("example.com", "example.com")]
        [InlineData("203.0.113.5", "203.0.113.5")]
        public void RegistrableDomains(string host, string expected) => Assert.Equal(expected, DomainUtil.RegistrableDomain(host));

        [Theory]
        [InlineData("http://user:pw@evil.example/login", "evil.example", true, null)]
        [InlineData("https://[2001:db8::1]:8443/x", "2001:db8::1", false, 8443)]
        [InlineData("www.example.com/path", "www.example.com", false, null)]
        [InlineData("https://xn--pypal-4ve.com/", "xn--pypal-4ve.com", false, null)]
        public void ParsesUrlsWithoutResolvingThem(string raw, string host, bool userInfo, int? port)
        {
            var url = UrlInfo.Parse(raw);
            Assert.Equal(host, url.Host);
            Assert.Equal(userInfo, url.HasUserInfo);
            Assert.Equal(port, url.Port);
        }

        [Fact]
        public void DetectsIpLiteralsIncludingIntegerForm()
        {
            Assert.True(DomainUtil.IsIpAddress("198.51.100.7"));
            Assert.True(DomainUtil.IsIpAddress("3232235777"));
            Assert.True(DomainUtil.IsIpAddress("2001:db8::1"));
            Assert.False(DomainUtil.IsIpAddress("999.1.1.1"));
            Assert.False(DomainUtil.IsIpAddress("example.com"));
        }

        [Fact]
        public void TextNormalizerFindsInvisibleCharactersAndHomoglyphs()
        {
            Assert.Equal(2, TextNormalizer.CountInvisible("a​b­c"));
            Assert.Equal("abc", TextNormalizer.Clean("a​b­c"));
            Assert.True(TextNormalizer.HasMixedScriptWord("Pаypal"));
            Assert.False(TextNormalizer.HasMixedScriptWord("Привет world"));
            Assert.Equal("Paypal", TextNormalizer.FoldHomoglyphs("Pаypal"));
            Assert.Equal("ABC123", TextNormalizer.Clean("ＡＢＣ１２３"));
        }

        private static AuthenticationResult Auth(string headers, params string[] trusted) =>
            AuthenticationAnalyzer.Analyze(MimeMessageParser.ParseHeaders(headers), trusted);

        [Fact]
        public void AuthenticationTrustsConfiguredServerOnly()
        {
            var r = Auth("Authentication-Results: mx.mine.example; spf=pass; dmarc=pass header.from=a.example\nReceived: from x by mx.mine.example\nReceived: from y by z", "mx.mine.example");
            Assert.True(r.HasTrustedResults);
            Assert.Equal("pass", r.Dmarc);
            var untrusted = Auth("Authentication-Results: mx.other.example; spf=fail; dmarc=fail\nReceived: from x by mx.mine.example\nReceived: from y by z", "mx.mine.example");
            Assert.False(untrusted.HasTrustedResults);
            Assert.Equal(1, untrusted.IgnoredHeaderCount);
        }

        [Fact]
        public void AuthenticationWithoutConfigurationTrustsOnlyTheTopReceivingServer()
        {
            var own = Auth("Received: from x by mx1.mine.example\nAuthentication-Results: mx2.mine.example; dkim=fail\nReceived: from y by z");
            Assert.True(own.HasTrustedResults);
            Assert.Equal("fail", own.Dkim);
            var forged = Auth("Received: from x by mx1.mine.example\nReceived: from y by sender.example\nAuthentication-Results: mx1.mine.example; dmarc=pass");
            Assert.False(forged.HasTrustedResults);
        }

        [Fact]
        public void MissingAuthenticationIsUnknownNotFailed()
        {
            var result = new SpamClassifier(new SpamFilter.Core.Training.InMemoryTrainingStore(), FilterSettings.CreateDefault())
                .Classify(MimeMessageParser.Parse("From: a@b.example\nMessage-ID: <1@b.example>\nSubject: hello\n\nhi"), SenderLists.Empty);
            Assert.Contains("AUTH_UNKNOWN", result.ReasonCodes);
            Assert.DoesNotContain(result.Reasons, r => r.Code.StartsWith("AUTH_") && r.Points > 0);
        }

        [Fact]
        public void ReceivedSpfIsUsedOnlyFromTheReceivingBlock()
        {
            var r = Auth("Received-SPF: fail (mx.mine.example: domain does not designate)\nReceived: from x by mx.mine.example\nReceived: from y by z");
            Assert.Equal("fail", r.Spf);
            var forged = Auth("Received: from x by mx.mine.example\nReceived: from y by z\nReceived-SPF: pass");
            Assert.Null(forged.Spf);
        }

        [Fact]
        public void SenderListEntriesAreValidatedAndNormalised()
        {
            Assert.True(SenderLists.IsValidEntry("User@Example.com"));
            Assert.True(SenderLists.IsValidEntry("@example.com"));
            Assert.True(SenderLists.IsValidEntry("*.example.com"));
            Assert.False(SenderLists.IsValidEntry("not an address"));
            Assert.False(SenderLists.IsValidEntry("localhost"));
            Assert.Equal("example.com", SenderLists.NormalizeEntry("*.Example.com."));
        }

        [Fact]
        public void SettingsNormaliseKeepsSpamAboveSuspicious()
        {
            var s = FilterSettings.CreateDefault();
            s.SuspiciousThreshold = 90;
            s.SpamThreshold = 40;
            s.TrustedAuthServIds = new System.Collections.Generic.List<string> { " MX.Example.com ", "", "mx.example.com" };
            s.Normalize();
            Assert.True(s.SpamThreshold > s.SuspiciousThreshold);
            Assert.Equal(new[] { "mx.example.com" }, s.TrustedAuthServIds);
            var clone = s.Clone();
            clone.TrustedAuthServIds.Add("other");
            Assert.Single(s.TrustedAuthServIds);
        }

        [Fact]
        public void ChiSquaredTailsAreAccurateAndComplementary()
        {
            var (lower, upper) = BayesianCombiner.ChiSquaredTails(10, 4);
            Assert.Equal(1.0, lower + upper, 12);
            Assert.Equal(0.040427, upper, 5);
            var (tinyLower, _) = BayesianCombiner.ChiSquaredTails(0.001, 40);
            Assert.True(tinyLower > 0 && tinyLower < 1e-40);
            var (_, tinyUpper) = BayesianCombiner.ChiSquaredTails(1200, 10);
            Assert.True(tinyUpper > 0 && tinyUpper < 1e-100);
        }

        [Fact]
        public void LargeMessagesClassifyQuickly()
        {
            var body = string.Concat(Enumerable.Repeat("<p>Lorem ipsum dolor sit amet <a href='https://example.com/x'>link</a></p>", 8000));
            var message = MimeMessageParser.Parse("From: a@b.example\nMessage-ID: <big@b.example>\nContent-Type: text/html\n\n" + body);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            new SpamClassifier(new SpamFilter.Core.Training.InMemoryTrainingStore(), FilterSettings.CreateDefault()).Classify(message, SenderLists.Empty);
            Assert.True(sw.Elapsed.TotalSeconds < 5, sw.Elapsed.ToString());
        }
    }
}
