using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpamFilter.Core;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Diagnostics;
using SpamFilter.Core.Processing;
using SpamFilter.Core.Training;
using SpamFilter.Outlook.Mail;
using SpamFilter.Storage;
using SpamFilter.UI;
using Ol = Microsoft.Office.Interop.Outlook;
using WinForms = System.Windows.Forms;

namespace SpamFilter.Outlook
{
    /// <summary>
    /// Composition root of the add-in. Created on Outlook's UI thread at startup; owns storage, the processing pipeline,
    /// mail intake and the services behind the Ribbon, the management windows and the automation object.
    /// </summary>
    public sealed class AddInController : ISpamFilterHost, IDisposable
    {
        private readonly Ol.Application _application;
        private readonly AppDataPaths _paths;
        private readonly object _settingsGate = new object();
        private SynchronizationContext _uiContext;
        private FilterSettings _settings;
        private SenderLists _senderLists;
        private OutlookMailbox _mailbox;
        private ProcessingPipeline _pipeline;
        private ReconciliationPlanner _planner;
        private QuarantineService _quarantineService;
        private FeedbackService _feedback;
        private BulkTrainer _bulkTrainer;
        private MailIntake _intake;
        private PipelineContext _context;
        private bool _disposed;

        public AddInController(Ol.Application application, AppDataPaths paths = null)
        {
            _application = application ?? throw new ArgumentNullException(nameof(application));
            _paths = paths ?? AppDataPaths.Default;
        }

        public bool IsStarted { get; private set; }

        public string StartupError { get; private set; }

        public bool RibbonLoaded { get; set; }

        public SpamFilterDatabase Database { get; private set; }

        public SenderListRepository Lists { get; private set; }

        public QuarantineRepository Quarantine { get; private set; }

        public StatisticsRepository Statistics { get; private set; }

        public SqliteTrainingStore Training { get; private set; }

        public TrainingDataPorter Porter { get; private set; }

        public ProcessingLedger Ledger { get; private set; }

        public Trainer Trainer { get; private set; }

        public IDiagnosticLog Log { get; private set; } = NullDiagnosticLog.Instance;

        public string LogDirectory => _paths.LogDirectory;

        public string BackupDirectory => _paths.BackupDirectory;

        internal Ol.Application Application => _application;

        internal MailIntake Intake => _intake;

        internal ProcessingPipeline Pipeline => _pipeline;

        internal FeedbackService Feedback => _feedback;

        internal OutlookMailbox Mailbox => _mailbox;

        /// <summary>Starts all services. Failures are contained: Outlook keeps working and the Ribbon reports the problem.</summary>
        public void Start()
        {
            try
            {
                if (SynchronizationContext.Current == null)
                {
                    SynchronizationContext.SetSynchronizationContext(new WinForms.WindowsFormsSynchronizationContext());
                }
                _uiContext = SynchronizationContext.Current;
                Directory.CreateDirectory(_paths.Root);
                Database = OpenDatabaseSafely();
                var settingsRepository = new SettingsRepository(Database);
                _settings = settingsRepository.Load();
                Log = new FileDiagnosticLog(_paths.LogDirectory, () => GetSettings().DiagnosticLevel);
                Lists = new SenderListRepository(Database);
                Lists.Changed += (s, e) => RefreshSenderLists();
                RefreshSenderLists();
                Quarantine = new QuarantineRepository(Database);
                Statistics = new StatisticsRepository(Database);
                Training = new SqliteTrainingStore(Database);
                Porter = new TrainingDataPorter(Training);
                Ledger = new ProcessingLedger(Database);
                Trainer = new Trainer(Training);
                _mailbox = new OutlookMailbox(_application);

                var classifier = new ClassificationService(Training, GetSettings, () => _senderLists);
                _context = new PipelineContext
                {
                    Classifier = classifier,
                    Ledger = Ledger,
                    Quarantine = Quarantine,
                    Statistics = Statistics,
                    Settings = GetSettings,
                    Mailbox = _mailbox,
                    Dispatcher = new SynchronizationContextDispatcher(_uiContext),
                    Log = Log,
                };
                _pipeline = new ProcessingPipeline(_context);
                _planner = new ReconciliationPlanner(Ledger, _pipeline.IsInFlight, GetSettings);
                _quarantineService = new QuarantineService(_context, Trainer);
                _feedback = new FeedbackService(_context, Trainer, _quarantineService);
                _bulkTrainer = new BulkTrainer(Trainer, classifier);
                _intake = new MailIntake(_application, () => _pipeline, () => _planner, GetSettings, Log);
                _intake.Start();
                Housekeeping();
                IsStarted = true;
                Log.Write(DiagnosticLevel.Info, "Started", "version " + typeof(AddInController).Assembly.GetName().Version + " accounts " + _intake.Accounts.Count);
            }
            catch (Exception ex)
            {
                StartupError = ex.Message;
                Log.Write(DiagnosticLevel.Error, "StartupFailed", ex.GetType().Name + ": " + ex.Message);
                WriteEmergencyLog(ex);
            }
        }

        private SpamFilterDatabase OpenDatabaseSafely()
        {
            try
            {
                return SpamFilterDatabase.Open(_paths.DatabasePath);
            }
            catch (Microsoft.Data.Sqlite.SqliteException)
            {
                // A corrupt database must not stop Outlook. Keep it aside for recovery and start a fresh one.
                var aside = _paths.DatabasePath + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                File.Move(_paths.DatabasePath, aside);
                StartupError = "The spam filter database was damaged and has been replaced. The old file was kept as " + aside;
                return SpamFilterDatabase.Open(_paths.DatabasePath);
            }
        }

        private void WriteEmergencyLog(Exception ex)
        {
            try
            {
                Directory.CreateDirectory(_paths.LogDirectory);
                File.AppendAllText(Path.Combine(_paths.LogDirectory, "startup-errors.log"),
                    DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + " " + ex.GetType().FullName + ": " + FileDiagnosticLog.Sanitize(ex.Message) + Environment.NewLine);
            }
            catch (Exception)
            {
            }
        }

        private void Housekeeping()
        {
            Task.Run(() =>
            {
                try
                {
                    Ledger.PurgeCompletedBefore(DateTimeOffset.UtcNow.AddDays(-180));
                    Statistics.PurgeOlderThan(DateTimeOffset.UtcNow.AddDays(-400));
                }
                catch (Exception ex)
                {
                    Log.Write(DiagnosticLevel.Error, "HousekeepingFailed", ex.GetType().Name);
                }
            });
        }

        private void RefreshSenderLists()
        {
            var lists = Lists.ToSenderLists();
            lock (_settingsGate) _senderLists = lists;
        }

        public FilterSettings GetSettings()
        {
            lock (_settingsGate) return (_settings ?? FilterSettings.CreateDefault()).Clone();
        }

        public void SaveSettings(FilterSettings settings)
        {
            new SettingsRepository(Database).Save(settings);
            var reloaded = new SettingsRepository(Database).Load();
            lock (_settingsGate) _settings = reloaded;
            _intake?.ApplySettings();
            Log.Write(DiagnosticLevel.Info, "SettingsSaved", "audit " + reloaded.AuditOnly + " auto " + reloaded.AutoFilteringEnabled);
        }

        public void UpdateSettings(Action<FilterSettings> change)
        {
            var s = GetSettings();
            change(s);
            SaveSettings(s);
        }

        public IReadOnlyList<AccountInfo> GetAccounts()
        {
            var list = new List<AccountInfo>();
            if (_intake == null) return list;
            _intake.DiscoverAccounts();
            foreach (var account in _intake.Accounts)
            {
                list.Add(new AccountInfo(account.StoreId, account.DisplayName, true, _mailbox.GetDefaultJunkFolder(account.StoreId)?.Path));
            }
            return list;
        }

        public FolderRef PickFolder()
        {
            Ol.MAPIFolder folder = null;
            try
            {
                folder = _application.Session.PickFolder();
                return OutlookMailbox.ToRef(folder);
            }
            finally
            {
                ComRelease.Release(folder);
            }
        }

        public string DescribeFolder(string folderId) => _mailbox?.FindFolder(folderId)?.Path ?? "(folder not found - choose again)";

        public RestoreOutcome Restore(long recordId, bool trainAsLegitimate) => _quarantineService.Restore(recordId, trainAsLegitimate);

        public bool ConfirmSpam(long recordId)
        {
            var record = Quarantine.Get(recordId);
            if (record == null) return false;
            var message = _mailbox.LoadMessage(new MessageLocator(record.StoreId, record.QuarantineFolderId, record.EntryId));
            if (message == null) return false;
            Ledger.SetUserOverride(record.MessageKey, TrainingLabel.Spam);
            Trainer.Train(message, record.MessageKey, TrainingLabel.Spam, "user");
            return true;
        }

        /// <summary>Reads a folder in small batches on the UI thread and trains in the background.</summary>
        public async Task<BulkTrainingSummary> TrainFromFolderAsync(FolderRef folder, BulkTrainingOptions options, IProgress<BulkTrainingProgress> progress, CancellationToken cancellationToken)
        {
            if (folder == null) throw new ArgumentNullException(nameof(folder));
            if (options?.Label == null) throw new ArgumentException("Choose whether the folder contains spam or legitimate mail.");
            var entryIds = ListEntryIds(folder, options.MaxMessages ?? 1000);
            var total = new BulkTrainingSummary();
            var account = _intake?.Accounts.FirstOrDefault(a => a.StoreId == folder.StoreId)?.DisplayName ?? string.Empty;
            for (var offset = 0; offset < entryIds.Count; offset += 25)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    total.Cancelled = true;
                    break;
                }
                var batch = new List<BulkTrainingItem>();
                foreach (var entryId in entryIds.Skip(offset).Take(25))
                {
                    object item = null;
                    try
                    {
                        item = _application.Session.GetItemFromID(entryId, folder.StoreId);
                        if (item is Ol.MailItem mail)
                        {
                            var snapshot = MessageExtractor.Snapshot(mail, account);
                            batch.Add(new BulkTrainingItem(snapshot.Message, snapshot.MessageKey));
                        }
                    }
                    catch (Exception)
                    {
                        total.Failed++;
                    }
                    finally
                    {
                        ComRelease.Release(item);
                    }
                }
                var batchOptions = new BulkTrainingOptions { Label = options.Label, ExcludeSuspiciousFromLegitimate = options.ExcludeSuspiciousFromLegitimate, Source = options.Source };
                var summary = await Task.Run(() => _bulkTrainer.Train(batch, batchOptions, cancellationToken), cancellationToken).ConfigureAwait(true);
                total.Add(summary);
                foreach (var b in batch.Where(b => !summary.ExcludedMessageKeys.Contains(b.MessageKey)))
                {
                    Ledger.SetUserOverride(b.MessageKey, options.Label.Value);
                }
                progress?.Report(new BulkTrainingProgress(Math.Min(entryIds.Count, offset + 25), total.Trained + total.Corrected));
            }
            Log.Write(DiagnosticLevel.Info, "BulkTraining", options.Label + " " + total);
            return total;
        }

        private List<string> ListEntryIds(FolderRef folderRef, int max)
        {
            var ids = new List<string>();
            Ol.MAPIFolder folder = null;
            Ol.Table table = null;
            Ol.Columns columns = null;
            try
            {
                folder = _application.Session.GetFolderFromID(folderRef.FolderId, folderRef.StoreId);
                table = folder.GetTable(Type.Missing, Ol.OlTableContents.olUserItems);
                columns = table.Columns;
                columns.RemoveAll();
                columns.Add("EntryID");
                columns.Add("MessageClass");
                table.Sort("[ReceivedTime]", true);
                while (!table.EndOfTable && ids.Count < max)
                {
                    var row = table.GetNextRow();
                    try
                    {
                        if ((row[2] as string ?? string.Empty).StartsWith("IPM.Note", StringComparison.OrdinalIgnoreCase)) ids.Add(row[1] as string);
                    }
                    finally
                    {
                        ComRelease.Release(row);
                    }
                }
            }
            finally
            {
                ComRelease.Release(columns);
                ComRelease.Release(table);
                ComRelease.Release(folder);
            }
            return ids;
        }

        /// <summary>Snapshots the given mail items (UI thread), ignoring anything that is not an e-mail.</summary>
        internal List<MessageSnapshot> SnapshotItems(IEnumerable<object> items)
        {
            var list = new List<MessageSnapshot>();
            foreach (var item in items)
            {
                try
                {
                    if (!(item is Ol.MailItem mail)) continue;
                    Ol.MAPIFolder parent = null;
                    string account;
                    try
                    {
                        parent = mail.Parent as Ol.MAPIFolder;
                        var storeId = parent?.StoreID;
                        account = _intake?.Accounts.FirstOrDefault(a => a.StoreId == storeId)?.DisplayName ?? string.Empty;
                    }
                    finally
                    {
                        ComRelease.Release(parent);
                    }
                    list.Add(MessageExtractor.Snapshot(mail, account));
                }
                catch (Exception ex)
                {
                    Log.Write(DiagnosticLevel.Error, "SnapshotFailed", ex.GetType().Name);
                }
            }
            return list;
        }

        /// <summary>User feedback: trains in the background, then moves/restores on the UI thread.</summary>
        internal async Task<string> ApplyFeedbackAsync(List<MessageSnapshot> snapshots, TrainingLabel label, bool moveSpam)
        {
            if (snapshots.Count == 0) return "Select one or more e-mail messages first.";
            await Task.Run(() =>
            {
                foreach (var s in snapshots) _feedback.Train(s, label);
            }).ConfigureAwait(true);
            var outcomes = snapshots.Select(s => _feedback.ApplyMailboxAction(s, label, moveSpam)).ToList();
            var noFolder = outcomes.Count(o => o == FeedbackOutcome.NoQuarantineFolder);
            var failed = outcomes.Count(o => o == FeedbackOutcome.Failed || o == FeedbackOutcome.Refused);
            var parts = new List<string>
            {
                string.Format(CultureInfo.CurrentCulture, "Learned from {0} message(s) as {1}.", snapshots.Count, label == TrainingLabel.Spam ? "spam" : "legitimate"),
            };
            if (noFolder > 0) parts.Add(noFolder + " could not be moved because the account has no junk folder. Choose a quarantine folder in Settings.");
            if (failed > 0) parts.Add(failed + " could not be moved; they were left where they are.");
            return string.Join(" ", parts);
        }

        /// <summary>Classifies all unprocessed messages in each monitored inbox (up to 2000 per account, last 90 days).</summary>
        internal int ScanInboxes() => _intake?.Reconcile(24 * 90, 2000) ?? 0;

        internal ReconciliationPlanner Planner => _planner;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                _intake?.Dispose();
                _pipeline?.Dispose();
                Log.Write(DiagnosticLevel.Info, "Stopped", string.Empty);
            }
            catch (Exception ex)
            {
                WriteEmergencyLog(ex);
            }
            finally
            {
                Database?.Dispose();
            }
        }
    }
}
