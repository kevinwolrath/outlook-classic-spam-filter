using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using SpamFilter.Storage;

namespace SpamFilter.UI
{
    public sealed class BarItem
    {
        public string Label { get; set; }

        public int Total { get; set; }

        public double SpamHeight { get; set; }

        public double SuspiciousHeight { get; set; }

        public string Tooltip { get; set; }
    }

    public sealed class IndicatorRow
    {
        public string Name { get; set; }

        public string Code { get; set; }

        public int Count { get; set; }
    }

    public partial class StatisticsWindow : Window
    {
        private const double MaxBarHeight = 110;

        private static readonly Dictionary<string, string> IndicatorNames = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["AUTH_DMARC_FAIL"] = "DMARC authentication failed",
            ["AUTH_SPF_FAIL"] = "SPF authentication failed",
            ["AUTH_SPF_SOFTFAIL"] = "SPF soft fail",
            ["AUTH_DKIM_FAIL"] = "DKIM signature invalid",
            ["LINK_TEXT_MISMATCH"] = "Misleading link text",
            ["URL_IP_HOST"] = "Link to bare IP address",
            ["URL_SHORTENER"] = "URL shortener",
            ["URL_PUNYCODE"] = "Look-alike (punycode) domain",
            ["URL_USERINFO"] = "Obscured link destination",
            ["SUSPICIOUS_TLD"] = "Frequently abused domain ending",
            ["DISPLAY_NAME_BRAND_SPOOF"] = "Brand impersonation in sender name",
            ["DISPLAY_NAME_EMAIL_MISMATCH"] = "Sender name shows another address",
            ["REPLY_TO_MISMATCH"] = "Replies redirected to another domain",
            ["REPLY_TO_FREEMAIL"] = "Replies redirected to free-mail",
            ["FAKE_REPLY_SUBJECT"] = "Fake reply subject",
            ["SUBJECT_ALL_CAPS"] = "Subject in capitals",
            ["SUBJECT_EXCESSIVE_PUNCTUATION"] = "Excessive punctuation",
            ["SPAM_PHRASE"] = "Common spam phrase",
            ["PHISHING_PHRASE"] = "Credential phishing phrase",
            ["ATTACHMENT_EXECUTABLE"] = "Dangerous attachment type",
            ["ATTACHMENT_DOUBLE_EXTENSION"] = "Disguised attachment",
            ["ATTACHMENT_MACRO"] = "Macro-enabled attachment",
            ["ATTACHMENT_HTML"] = "Web page attachment",
            ["ATTACHMENT_ARCHIVE"] = "Archive attachment",
            ["OBFUSCATION_ZERO_WIDTH"] = "Invisible characters",
            ["OBFUSCATION_MIXED_SCRIPT"] = "Look-alike letters",
            ["OBFUSCATION_HTML_ENTITIES"] = "Encoded text",
            ["HTML_HIDDEN_TEXT"] = "Hidden text",
            ["HTML_TRACKING_PIXEL"] = "Tracking pixel",
            ["HTML_FORM"] = "Embedded form",
            ["HTML_SCRIPT"] = "Embedded script",
            ["HTML_IMAGE_ONLY"] = "Image-only message",
            ["MISSING_MESSAGE_ID"] = "Missing Message-ID",
            ["MISSING_FROM"] = "Missing sender",
            ["BAYES_SPAM"] = "Learned spam content",
            ["SENDER_BLOCKLISTED"] = "Blocked sender",
            ["MANY_LINKS"] = "Very many links",
            ["URL_NONSTANDARD_PORT"] = "Unusual link port",
            ["URL_SCRIPT_SCHEME"] = "Script link",
        };

        private readonly ISpamFilterHost _host;

        public StatisticsWindow(ISpamFilterHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            Resources.MergedDictionaries.Add(UiHelpers.LoadTheme());
            InitializeComponent();
            Refresh();
        }

        public static void ShowFor(ISpamFilterHost host, IntPtr owner)
        {
            var window = new StatisticsWindow(host);
            UiHelpers.SetOwner(window, owner);
            window.ShowDialog();
        }

        private void Refresh()
        {
            var s = _host.Statistics.GetSummary(DateTimeOffset.UtcNow);
            var settings = _host.GetSettings();
            Tiles.Children.Clear();
            AddTile("Emails processed", s.TotalProcessed.ToString("N0", CultureInfo.CurrentCulture));
            AddTile("Spam detected", s.SpamDetected.ToString("N0", CultureInfo.CurrentCulture));
            AddTile("Suspicious", s.SuspiciousDetected.ToString("N0", CultureInfo.CurrentCulture));
            AddTile("Legitimate", s.LegitimateDetected.ToString("N0", CultureInfo.CurrentCulture));
            AddTile("Quarantined", s.Quarantined.ToString("N0", CultureInfo.CurrentCulture));
            AddTile("False positives corrected", s.FalsePositivesCorrected.ToString("N0", CultureInfo.CurrentCulture));
            AddTile("Missed spam corrected", s.FalseNegativesCorrected.ToString("N0", CultureInfo.CurrentCulture));
            AddTile("Training samples", s.SpamTrainingSamples.ToString("N0", CultureInfo.CurrentCulture) + " spam / " + s.LegitimateTrainingSamples.ToString("N0", CultureInfo.CurrentCulture) + " legitimate");
            AddTile("Average classification time", s.AverageClassificationMilliseconds.ToString("0.0", CultureInfo.CurrentCulture) + " ms");
            AddTile("Mode", settings.AuditOnly ? "Audit only" : settings.AutoFilteringEnabled ? "Quarantining" : "Off");

            DailyBars.ItemsSource = Bars(s.Daily, p => p.PeriodStart.ToString("dd.MM", CultureInfo.CurrentCulture));
            WeeklyBars.ItemsSource = Bars(s.Weekly, p => p.PeriodStart.ToString("dd.MM", CultureInfo.CurrentCulture));
            IndicatorsGrid.ItemsSource = s.TopIndicators.Select(i => new IndicatorRow
            {
                Code = i.Code,
                Count = i.Count,
                Name = IndicatorNames.TryGetValue(i.Code, out var name) ? name : i.Code,
            }).ToList();
        }

        private static List<BarItem> Bars(IEnumerable<VolumePoint> points, Func<VolumePoint, string> label)
        {
            var list = points.ToList();
            var max = Math.Max(1, list.Count == 0 ? 1 : list.Max(p => p.Spam + p.Suspicious));
            return list.Select(p => new BarItem
            {
                Label = label(p),
                Total = p.Spam + p.Suspicious,
                SpamHeight = MaxBarHeight * p.Spam / max,
                SuspiciousHeight = MaxBarHeight * p.Suspicious / max,
                Tooltip = string.Format(CultureInfo.CurrentCulture, "{0:d}: {1} spam, {2} suspicious, {3} legitimate", p.PeriodStart, p.Spam, p.Suspicious, p.Legitimate),
            }).ToList();
        }

        private void AddTile(string caption, string value)
        {
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = value, FontSize = 20, FontWeight = FontWeights.SemiBold });
            panel.Children.Add(new TextBlock { Text = caption, Foreground = (System.Windows.Media.Brush)FindResource("SubtleBrush") });
            Tiles.Children.Add(new Border { Style = (Style)FindResource("Tile"), Child = panel });
        }

        private void OnRefresh(object sender, RoutedEventArgs e)
        {
            try
            {
                Refresh();
            }
            catch (Exception ex)
            {
                UiHelpers.ShowError(this, "Refreshing statistics", ex);
            }
        }

        private void OnClose(object sender, RoutedEventArgs e) => Close();
    }
}
