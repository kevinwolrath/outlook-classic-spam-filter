using System;
using System.Globalization;
using System.Threading;
using System.Windows;
using SpamFilter.Core.Processing;
using SpamFilter.Core.Training;

namespace SpamFilter.UI
{
    public partial class TrainFromFolderWindow : Window
    {
        private readonly ISpamFilterHost _host;
        private FolderRef _folder;
        private CancellationTokenSource _cts;

        public TrainFromFolderWindow(ISpamFilterHost host, FolderRef initialFolder = null)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            Resources.MergedDictionaries.Add(UiHelpers.LoadTheme());
            InitializeComponent();
            ExcludeBox.IsChecked = host.GetSettings().ExcludeSuspiciousFromLegitimateTraining;
            // Closing the window stops a running training run after the current batch.
            Closing += (s, e) => _cts?.Cancel();
            if (initialFolder != null) SetFolder(initialFolder);
        }

        public static void ShowFor(ISpamFilterHost host, IntPtr owner, FolderRef initialFolder)
        {
            var window = new TrainFromFolderWindow(host, initialFolder);
            UiHelpers.SetOwner(window, owner);
            window.ShowDialog();
        }

        private void SetFolder(FolderRef folder)
        {
            _folder = folder;
            FolderText.Text = folder.Path;
        }

        private void OnChooseFolder(object sender, RoutedEventArgs e)
        {
            try
            {
                var folder = _host.PickFolder();
                if (folder != null) SetFolder(folder);
            }
            catch (Exception ex)
            {
                UiHelpers.ShowError(this, "Choosing a folder", ex);
            }
        }

        private async void OnStart(object sender, RoutedEventArgs e)
        {
            if (_folder == null)
            {
                UiHelpers.Info(this, "Choose a folder first.");
                return;
            }
            if (SpamRadio.IsChecked != true && LegitimateRadio.IsChecked != true)
            {
                UiHelpers.Info(this, "Choose whether the folder contains spam or legitimate mail. The filter never guesses this.");
                return;
            }
            if (!int.TryParse(MaxBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var max) || max < 1 || max > 100000)
            {
                UiHelpers.Info(this, "Enter a maximum between 1 and 100000.");
                return;
            }
            var options = new BulkTrainingOptions
            {
                Label = SpamRadio.IsChecked == true ? TrainingLabel.Spam : TrainingLabel.Legitimate,
                ExcludeSuspiciousFromLegitimate = ExcludeBox.IsChecked == true,
                MaxMessages = max,
                Source = "folder",
            };
            _cts = new CancellationTokenSource();
            StartButton.IsEnabled = false;
            CancelButton.Content = "Cancel";
            Progress.IsIndeterminate = true;
            StatusText.Text = "Reading messages...";
            var progress = new Progress<BulkTrainingProgress>(p =>
            {
                Progress.IsIndeterminate = false;
                Progress.Maximum = max;
                Progress.Value = Math.Min(max, p.Processed);
                StatusText.Text = string.Format(CultureInfo.CurrentCulture, "Processed {0} messages, learned from {1}.", p.Processed, p.Trained);
            });
            try
            {
                var summary = await _host.TrainFromFolderAsync(_folder, options, progress, _cts.Token);
                Progress.IsIndeterminate = false;
                Progress.Value = Progress.Maximum;
                StatusText.Text = string.Format(CultureInfo.CurrentCulture,
                    "Done: learned from {0} new and {1} corrected messages; {2} were already trained; {3} were skipped because they look suspicious{4}{5}.",
                    summary.Trained, summary.Corrected, summary.AlreadyTrained, summary.ExcludedForReview,
                    summary.Failed > 0 ? "; " + summary.Failed + " could not be read" : string.Empty,
                    summary.Cancelled ? " (cancelled)" : string.Empty);
            }
            catch (Exception ex)
            {
                Progress.IsIndeterminate = false;
                StatusText.Text = string.Empty;
                UiHelpers.ShowError(this, "Training", ex);
            }
            finally
            {
                _cts.Dispose();
                _cts = null;
                StartButton.IsEnabled = true;
                CancelButton.Content = "Close";
            }
        }

        private void OnCancel(object sender, RoutedEventArgs e)
        {
            if (_cts != null)
            {
                _cts.Cancel();
                return;
            }
            Close();
        }
    }
}
