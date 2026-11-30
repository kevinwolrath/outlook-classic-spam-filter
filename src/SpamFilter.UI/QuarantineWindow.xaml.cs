using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Model;
using SpamFilter.Core.Mime;
using SpamFilter.Core.Processing;

namespace SpamFilter.UI
{
    public sealed class QuarantineRow
    {
        public QuarantineRow(QuarantineRecord record)
        {
            Record = record;
        }

        public QuarantineRecord Record { get; }

        public string Received => (Record.ReceivedAt ?? Record.QuarantinedAt).ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

        public string Sender => Record.Sender ?? string.Empty;

        public string Subject => Record.Subject ?? string.Empty;

        public double Score => Record.Score;

        public string ScoreText => Record.Score.ToString("0", CultureInfo.CurrentCulture);

        public string ReasonSummary => string.Join("; ", Record.Reasons.Where(r => r.Points > 0 || r.Code.StartsWith("SENDER_", StringComparison.Ordinal) || r.Code.StartsWith("USER_", StringComparison.Ordinal))
            .OrderByDescending(r => r.Points).Take(3).Select(r => r.Description));

        public string Account => Record.AccountName ?? string.Empty;

        public string OriginalFolder => Record.OriginalFolderPath ?? string.Empty;

        public string Status => Record.RestoredAt.HasValue ? "Restored" : "Quarantined";

        public string SenderAddress
        {
            get
            {
                var parsed = MimeMessageParser.ParseAddressList(Record.Sender ?? string.Empty).FirstOrDefault();
                return parsed != null && parsed.IsValid ? parsed.Address : null;
            }
        }
    }

    public partial class QuarantineWindow : Window
    {
        private readonly ISpamFilterHost _host;

        public QuarantineWindow(ISpamFilterHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            Resources.MergedDictionaries.Add(UiHelpers.LoadTheme());
            InitializeComponent();
            Refresh();
        }

        public static void ShowFor(ISpamFilterHost host, IntPtr owner)
        {
            var window = new QuarantineWindow(host);
            UiHelpers.SetOwner(window, owner);
            window.ShowDialog();
        }

        private void Refresh()
        {
            var rows = _host.Quarantine.List(ShowRestoredBox.IsChecked == true).Select(r => new QuarantineRow(r)).ToList();
            Grid.ItemsSource = rows;
            var active = rows.Count(r => !r.Record.RestoredAt.HasValue);
            CountText.Text = string.Format(CultureInfo.CurrentCulture, "{0} message(s) in quarantine. Quarantined messages stay in each account's quarantine folder on the server; nothing is deleted automatically.", active);
            DetailsBox.Text = string.Empty;
        }

        private List<QuarantineRow> Selected() => Grid.SelectedItems.Cast<QuarantineRow>().ToList();

        private void OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            var row = Selected().FirstOrDefault();
            if (row == null)
            {
                DetailsBox.Text = string.Empty;
                return;
            }
            var sb = new StringBuilder();
            sb.AppendLine(row.Subject);
            sb.AppendLine("From: " + row.Sender + "    Score: " + row.ScoreText + "    Account: " + row.Account + "    Original folder: " + row.OriginalFolder);
            sb.AppendLine();
            foreach (var reason in row.Record.Reasons.OrderByDescending(r => Math.Abs(r.Points)))
            {
                sb.AppendLine((reason.Points > 0 ? "+" : string.Empty) + reason.Points.ToString("0.#", CultureInfo.CurrentCulture) + "  " + reason.Description);
            }
            DetailsBox.Text = sb.ToString();
        }

        private void ForSelected(string action, Func<QuarantineRow, string> body)
        {
            var rows = Selected();
            if (rows.Count == 0)
            {
                UiHelpers.Info(this, "Select one or more messages first.");
                return;
            }
            var problems = new List<string>();
            foreach (var row in rows)
            {
                try
                {
                    var problem = body(row);
                    if (problem != null) problems.Add(row.Subject + ": " + problem);
                }
                catch (Exception ex)
                {
                    problems.Add(row.Subject + ": " + ex.Message);
                }
            }
            Refresh();
            if (problems.Count > 0) UiHelpers.Info(this, action + " did not complete for:\n\n" + string.Join("\n", problems.Take(10)));
        }

        private static string Describe(RestoreOutcome outcome)
        {
            switch (outcome)
            {
                case RestoreOutcome.Restored:
                    return null;
                case RestoreOutcome.AlreadyRestored:
                    return "already restored";
                case RestoreOutcome.NotFound:
                    return "no longer in quarantine";
                case RestoreOutcome.Refused:
                    return "the original folder belongs to another account";
                default:
                    return "the message could not be moved (it may have been moved or deleted in Outlook)";
            }
        }

        private void OnNotSpam(object sender, RoutedEventArgs e) =>
            ForSelected("Restore", row => row.Record.RestoredAt.HasValue ? "already restored" : Describe(_host.Restore(row.Record.Id, trainAsLegitimate: true)));

        private void OnRestore(object sender, RoutedEventArgs e) =>
            ForSelected("Restore", row => row.Record.RestoredAt.HasValue ? "already restored" : Describe(_host.Restore(row.Record.Id, trainAsLegitimate: false)));

        private void OnConfirmSpam(object sender, RoutedEventArgs e) =>
            ForSelected("Confirm spam", row => _host.ConfirmSpam(row.Record.Id) ? null : "the message could not be read for training");

        private void OnTrustSender(object sender, RoutedEventArgs e) =>
            ForSelected("Trust sender", row =>
            {
                var address = row.SenderAddress;
                if (address == null) return "no valid sender address";
                _host.Lists.Remove(address, ListKind.Block);
                _host.Lists.Add(address, ListKind.Allow);
                return null;
            });

        private void OnBlockSender(object sender, RoutedEventArgs e) =>
            ForSelected("Block sender", row =>
            {
                var address = row.SenderAddress;
                if (address == null) return "no valid sender address";
                _host.Lists.Remove(address, ListKind.Allow);
                _host.Lists.Add(address, ListKind.Block);
                return null;
            });

        private void OnRefresh(object sender, RoutedEventArgs e)
        {
            try
            {
                Refresh();
            }
            catch (Exception ex)
            {
                UiHelpers.ShowError(this, "Refreshing", ex);
            }
        }

        private void OnClose(object sender, RoutedEventArgs e) => Close();
    }
}
