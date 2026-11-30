using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using SpamFilter.Core;
using SpamFilter.Core.Classification;
using SpamFilter.Storage;

namespace SpamFilter.UI
{
    public sealed class AccountRow : INotifyPropertyChanged
    {
        private bool _enabled;
        private string _quarantineFolderId;
        private string _quarantineDisplay;

        public string StoreId { get; set; }

        public string DisplayName { get; set; }

        public string Kind { get; set; }

        public string DefaultJunkPath { get; set; }

        public bool Enabled
        {
            get => _enabled;
            set
            {
                _enabled = value;
                Changed(nameof(Enabled));
            }
        }

        public string QuarantineFolderId
        {
            get => _quarantineFolderId;
            set
            {
                _quarantineFolderId = value;
                Changed(nameof(QuarantineFolderId));
            }
        }

        public string QuarantineDisplay
        {
            get => _quarantineDisplay;
            set
            {
                _quarantineDisplay = value;
                Changed(nameof(QuarantineDisplay));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public partial class SettingsWindow : Window
    {
        private readonly ISpamFilterHost _host;
        private readonly ObservableCollection<AccountRow> _accounts = new ObservableCollection<AccountRow>();
        private FilterSettings _settings;

        public SettingsWindow(ISpamFilterHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            Resources.MergedDictionaries.Add(UiHelpers.LoadTheme());
            InitializeComponent();
            LogLevelBox.ItemsSource = Enum.GetValues(typeof(DiagnosticLevel));
            AccountsGrid.ItemsSource = _accounts;
            Load();
        }

        public static void ShowFor(ISpamFilterHost host, IntPtr owner, int tab = 0)
        {
            var window = new SettingsWindow(host);
            UiHelpers.SetOwner(window, owner);
            window.Tabs.SelectedIndex = tab;
            window.ShowDialog();
        }

        private void Load()
        {
            _settings = _host.GetSettings();
            AutoFilteringBox.IsChecked = _settings.AutoFilteringEnabled;
            AuditOnlyBox.IsChecked = _settings.AuditOnly;
            FlagSuspiciousBox.IsChecked = _settings.FlagSuspicious;
            SuspiciousSlider.Value = _settings.SuspiciousThreshold;
            SpamSlider.Value = _settings.SpamThreshold;
            IntervalBox.Text = _settings.ReconciliationIntervalMinutes.ToString(CultureInfo.CurrentCulture);
            LookbackBox.Text = _settings.ReconciliationLookbackHours.ToString(CultureInfo.CurrentCulture);
            BatchBox.Text = _settings.ReconciliationBatchSize.ToString(CultureInfo.CurrentCulture);
            TrustedServersBox.Text = string.Join(Environment.NewLine, _settings.TrustedAuthServIds);
            PhrasesBox.Text = string.Join(Environment.NewLine, _settings.CustomSpamPhrases);
            MinTrainingBox.Text = _settings.MinTrainingPerClass.ToString(CultureInfo.CurrentCulture);
            ExcludeSuspiciousBox.IsChecked = _settings.ExcludeSuspiciousFromLegitimateTraining;
            LogLevelBox.SelectedItem = _settings.DiagnosticLevel;
            PathsText.Text = "Data folder: " + Path.GetDirectoryName(_host.Database.Path) + Environment.NewLine + "Log folder: " + _host.LogDirectory;

            _accounts.Clear();
            foreach (var account in _host.GetAccounts())
            {
                var folderId = _settings.GetQuarantineFolder(account.StoreId);
                _accounts.Add(new AccountRow
                {
                    StoreId = account.StoreId,
                    DisplayName = account.DisplayName,
                    Kind = account.IsImap ? "IMAP" : "Other",
                    DefaultJunkPath = account.DefaultJunkFolderPath,
                    Enabled = _settings.IsStoreEnabled(account.StoreId) && account.IsImap,
                    QuarantineFolderId = folderId,
                    QuarantineDisplay = folderId != null ? _host.DescribeFolder(folderId) : DefaultDisplay(account.DefaultJunkFolderPath),
                });
            }
            RefreshLists();
            RefreshTraining();
        }

        private static string DefaultDisplay(string junkPath) =>
            string.IsNullOrEmpty(junkPath) ? "(no junk folder found - choose one)" : junkPath + " (account junk folder)";

        private void RefreshLists()
        {
            AllowList.ItemsSource = _host.Lists.GetAll(ListKind.Allow).Select(e => e.Entry).ToList();
            BlockList.ItemsSource = _host.Lists.GetAll(ListKind.Block).Select(e => e.Entry).ToList();
        }

        private void RefreshTraining()
        {
            var counts = _host.Training.GetCorpusCounts();
            TrainingSummaryText.Text = string.Format(CultureInfo.CurrentCulture, "Trained messages: {0} spam, {1} legitimate.", counts.SpamMessages, counts.HamMessages);
        }

        private bool Collect()
        {
            var s = _settings.Clone();
            s.AutoFilteringEnabled = AutoFilteringBox.IsChecked == true;
            if (_settings.AuditOnly && AuditOnlyBox.IsChecked != true)
            {
                if (!UiHelpers.Confirm(this, "Switch off audit-only mode?\n\nMessages classified as spam will be moved into each account's quarantine folder (nothing is ever deleted)."))
                {
                    return false;
                }
            }
            s.AuditOnly = AuditOnlyBox.IsChecked == true;
            s.FlagSuspicious = FlagSuspiciousBox.IsChecked == true;
            s.SuspiciousThreshold = SuspiciousSlider.Value;
            s.SpamThreshold = SpamSlider.Value;
            if (s.SpamThreshold <= s.SuspiciousThreshold)
            {
                UiHelpers.Info(this, "The spam threshold must be higher than the suspicious threshold.");
                return false;
            }
            if (!TryInt(IntervalBox.Text, 1, 1440, "scan interval", out var interval) ||
                !TryInt(LookbackBox.Text, 1, 24 * 90, "look-back period", out var lookback) ||
                !TryInt(BatchBox.Text, 1, 5000, "messages per scan", out var batch) ||
                !TryInt(MinTrainingBox.Text, 1, 10000, "examples per class", out var minTraining))
            {
                return false;
            }
            s.ReconciliationIntervalMinutes = interval;
            s.ReconciliationLookbackHours = lookback;
            s.ReconciliationBatchSize = batch;
            s.MinTrainingPerClass = minTraining;
            s.TrustedAuthServIds = Lines(TrustedServersBox.Text);
            s.CustomSpamPhrases = Lines(PhrasesBox.Text);
            s.ExcludeSuspiciousFromLegitimateTraining = ExcludeSuspiciousBox.IsChecked == true;
            if (LogLevelBox.SelectedItem is DiagnosticLevel level) s.DiagnosticLevel = level;
            foreach (var row in _accounts)
            {
                s.DisabledStores.Remove(row.StoreId);
                if (!row.Enabled) s.DisabledStores.Add(row.StoreId);
                s.SetQuarantineFolder(row.StoreId, row.QuarantineFolderId);
            }
            s.Normalize();
            _host.SaveSettings(s);
            _settings = _host.GetSettings();
            return true;
        }

        private bool TryInt(string text, int min, int max, string name, out int value)
        {
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out value) && value >= min && value <= max) return true;
            UiHelpers.Info(this, string.Format(CultureInfo.CurrentCulture, "Enter a whole number between {0} and {1} for the {2}.", min, max, name));
            return false;
        }

        private static List<string> Lines(string text) =>
            (text ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

        private void OnOk(object sender, RoutedEventArgs e)
        {
            try
            {
                if (Collect()) DialogResult = true;
            }
            catch (Exception ex)
            {
                UiHelpers.ShowError(this, "Saving settings", ex);
            }
        }

        private void OnApply(object sender, RoutedEventArgs e)
        {
            try
            {
                if (Collect()) AuditOnlyBox.IsChecked = _settings.AuditOnly;
            }
            catch (Exception ex)
            {
                UiHelpers.ShowError(this, "Saving settings", ex);
            }
        }

        private void OnChooseFolder(object sender, RoutedEventArgs e)
        {
            if (!(AccountsGrid.SelectedItem is AccountRow row))
            {
                UiHelpers.Info(this, "Select an account first.");
                return;
            }
            try
            {
                var folder = _host.PickFolder();
                if (folder == null) return;
                if (!string.Equals(folder.StoreId, row.StoreId, StringComparison.Ordinal))
                {
                    UiHelpers.Info(this, "Choose a folder inside the same account. Messages are never moved between accounts.");
                    return;
                }
                row.QuarantineFolderId = folder.FolderId;
                row.QuarantineDisplay = folder.Path;
            }
            catch (Exception ex)
            {
                UiHelpers.ShowError(this, "Choosing a folder", ex);
            }
        }

        private void OnUseDefaultFolder(object sender, RoutedEventArgs e)
        {
            if (AccountsGrid.SelectedItem is AccountRow row)
            {
                row.QuarantineFolderId = null;
                row.QuarantineDisplay = DefaultDisplay(row.DefaultJunkPath);
            }
        }

        private void AddEntry(System.Windows.Controls.TextBox input, ListKind kind)
        {
            var entry = input.Text.Trim();
            if (!SenderLists.IsValidEntry(entry))
            {
                UiHelpers.Info(this, "Enter an e-mail address (name@example.com) or a domain (example.com).");
                return;
            }
            _host.Lists.Add(entry, kind);
            input.Clear();
            RefreshLists();
        }

        private void RemoveEntries(System.Windows.Controls.ListBox list, ListKind kind)
        {
            foreach (var entry in list.SelectedItems.Cast<string>().ToList()) _host.Lists.Remove(entry, kind);
            RefreshLists();
        }

        private void OnAddAllow(object sender, RoutedEventArgs e) => Guard("Adding the sender", () => AddEntry(AllowInput, ListKind.Allow));

        private void OnAddBlock(object sender, RoutedEventArgs e) => Guard("Adding the sender", () => AddEntry(BlockInput, ListKind.Block));

        private void OnRemoveAllow(object sender, RoutedEventArgs e) => Guard("Removing the sender", () => RemoveEntries(AllowList, ListKind.Allow));

        private void OnRemoveBlock(object sender, RoutedEventArgs e) => Guard("Removing the sender", () => RemoveEntries(BlockList, ListKind.Block));

        private void OnTrainFromFolder(object sender, RoutedEventArgs e)
        {
            Guard("Training", () =>
            {
                var window = new TrainFromFolderWindow(_host) { Owner = this };
                window.ShowDialog();
                RefreshTraining();
            });
        }

        private void OnExport(object sender, RoutedEventArgs e)
        {
            Guard("Exporting training data", () =>
            {
                var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Spam filter training (*.json)|*.json", FileName = "spamfilter-training-" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".json" };
                if (dialog.ShowDialog(this) != true) return;
                int count;
                using (var stream = File.Create(dialog.FileName)) count = _host.Porter.Export(stream);
                UiHelpers.Info(this, string.Format(CultureInfo.CurrentCulture, "Exported {0} trained messages.", count));
            });
        }

        private void OnImport(object sender, RoutedEventArgs e)
        {
            Guard("Importing training data", () =>
            {
                var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Spam filter training (*.json)|*.json" };
                if (dialog.ShowDialog(this) != true) return;
                var replace = MessageBox.Show(this, "Replace the existing training data?\n\nYes: replace everything.\nNo: merge with existing data.", "Spam Filter", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (replace == MessageBoxResult.Cancel) return;
                BackupDatabase("before-import");
                ImportSummary summary;
                using (var stream = File.OpenRead(dialog.FileName)) summary = _host.Porter.Import(stream, replace == MessageBoxResult.Yes ? ImportMode.Replace : ImportMode.Merge);
                RefreshTraining();
                UiHelpers.Info(this, string.Format(CultureInfo.CurrentCulture, "Imported {0}, corrected {1}, skipped {2}.", summary.Imported, summary.Corrected, summary.Skipped));
            });
        }

        private void OnResetTraining(object sender, RoutedEventArgs e)
        {
            Guard("Resetting training data", () =>
            {
                if (!UiHelpers.Confirm(this, "Delete all training data? Rule-based protection stays active. A backup of the database is written first.")) return;
                var backup = BackupDatabase("before-reset");
                _host.Porter.Reset();
                RefreshTraining();
                UiHelpers.Info(this, "Training data was reset. Backup: " + backup);
            });
        }

        private string BackupDatabase(string reason)
        {
            Directory.CreateDirectory(_host.BackupDirectory);
            var path = Path.Combine(_host.BackupDirectory, "spamfilter-" + reason + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".db");
            _host.Database.BackupTo(path);
            return path;
        }

        private void OnBackup(object sender, RoutedEventArgs e) => Guard("Backing up", () => UiHelpers.Info(this, "Backup written to " + BackupDatabase("manual")));

        private void OnOpenLogs(object sender, RoutedEventArgs e)
        {
            Guard("Opening the log folder", () =>
            {
                Directory.CreateDirectory(_host.LogDirectory);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = _host.LogDirectory, UseShellExecute = true });
            });
        }

        private void Guard(string action, Action body)
        {
            try
            {
                body();
            }
            catch (Exception ex)
            {
                UiHelpers.ShowError(this, action, ex);
            }
        }
    }
}
