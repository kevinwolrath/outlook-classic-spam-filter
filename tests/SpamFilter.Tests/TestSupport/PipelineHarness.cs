using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using SpamFilter.Core;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Processing;
using SpamFilter.Core.Training;
using SpamFilter.Storage;
using Xunit;

namespace SpamFilter.Tests.TestSupport
{
    public sealed class RecordingObserver : IPipelineObserver
    {
        private readonly object _gate = new object();
        private readonly List<int> _classification = new List<int>();
        private readonly List<int> _actions = new List<int>();
        private readonly List<string> _failures = new List<string>();

        public IReadOnlyList<int> ClassificationThreadIds
        {
            get
            {
                lock (_gate) return _classification.ToList();
            }
        }

        public IReadOnlyList<int> ActionThreadIds
        {
            get
            {
                lock (_gate) return _actions.ToList();
            }
        }

        public IReadOnlyList<string> Failures
        {
            get
            {
                lock (_gate) return _failures.ToList();
            }
        }

        public void OnClassified(MessageSnapshot snapshot, ClassificationResult result, int threadId)
        {
            lock (_gate) _classification.Add(threadId);
        }

        public void OnActionExecuted(MessageSnapshot snapshot, ProcessingAction action, int threadId)
        {
            lock (_gate) _actions.Add(threadId);
        }

        public void OnFailed(MessageSnapshot snapshot, string stage, Exception error)
        {
            lock (_gate) _failures.Add(stage + ":" + error.GetType().Name);
        }
    }

    /// <summary>Wires the real engine, real SQLite storage and the real pipeline to an in-memory mailbox and a simulated UI thread.</summary>
    public sealed class PipelineHarness : IDisposable
    {
        public const string StoreA = "STORE-A";
        public const string StoreB = "STORE-B";

        private readonly TempDirectory _dir = new TempDirectory();
        private readonly object _settingsGate = new object();
        private FilterSettings _settings;

        public PipelineHarness()
        {
            Database = SpamFilterDatabase.Open(_dir.File("spamfilter.db"));
            SettingsRepository = new SettingsRepository(Database);
            _settings = SettingsRepository.Load();
            Lists = new SenderListRepository(Database);
            Ledger = new ProcessingLedger(Database);
            Quarantine = new QuarantineRepository(Database);
            Statistics = new StatisticsRepository(Database);
            TrainingStore = new SqliteTrainingStore(Database);
            Trainer = new Trainer(TrainingStore);
            Mailbox = new InMemoryMailbox();
            Mailbox.AddStore(StoreA, "office@corp-mail.example");
            Mailbox.AddStore(StoreB, "private@home-mail.example");
            Ui = new UiThread();
            Observer = new RecordingObserver();
            CreatePipeline();
        }

        public SpamFilterDatabase Database { get; }

        public SettingsRepository SettingsRepository { get; }

        public SenderListRepository Lists { get; }

        public ProcessingLedger Ledger { get; }

        public QuarantineRepository Quarantine { get; }

        public StatisticsRepository Statistics { get; }

        public SqliteTrainingStore TrainingStore { get; }

        public Trainer Trainer { get; }

        public InMemoryMailbox Mailbox { get; }

        public UiThread Ui { get; }

        public int UiThreadId => Ui.ThreadId;

        public RecordingObserver Observer { get; }

        public PipelineContext Context { get; private set; }

        public ProcessingPipeline Pipeline { get; private set; }

        public QuarantineService QuarantineService { get; private set; }

        public ReconciliationPlanner Reconciliation { get; private set; }

        public FilterSettings CurrentSettings
        {
            get
            {
                lock (_settingsGate) return _settings.Clone();
            }
        }

        private void CreatePipeline()
        {
            Context = new PipelineContext
            {
                Classifier = new ClassificationService(TrainingStore, () => CurrentSettings, Lists.ToSenderLists),
                Ledger = Ledger,
                Quarantine = Quarantine,
                Statistics = Statistics,
                Settings = () => CurrentSettings,
                Mailbox = Mailbox,
                Dispatcher = Ui,
                Observer = Observer,
            };
            Pipeline = new ProcessingPipeline(Context);
            QuarantineService = new QuarantineService(Context, Trainer);
            Reconciliation = new ReconciliationPlanner(Ledger, Pipeline.IsInFlight, () => CurrentSettings);
        }

        public void RestartPipeline()
        {
            Pipeline.Dispose();
            CreatePipeline();
        }

        public void UpdateSettings(Action<FilterSettings> change)
        {
            lock (_settingsGate)
            {
                var copy = _settings.Clone();
                change(copy);
                SettingsRepository.Save(copy);
                _settings = SettingsRepository.Load();
            }
        }

        public MessageSnapshot Deliver(string storeId, string fixture, string folderId = null, string uniqueSuffix = null)
        {
            var raw = Fixtures.Raw(fixture);
            if (uniqueSuffix != null)
            {
                var regex = new Regex(@"^Message-ID:\s*<", RegexOptions.Multiline | RegexOptions.IgnoreCase);
                raw = regex.IsMatch(raw)
                    ? regex.Replace(raw, "Message-ID: <" + uniqueSuffix + ".", 1)
                    : "Message-ID: <" + uniqueSuffix + ".generated@fixture.example>\n" + raw;
            }
            return Mailbox.Deliver(storeId, raw, folderId);
        }

        public async Task WaitIdleAsync()
        {
            Assert.True(await Pipeline.WhenIdleAsync(TimeSpan.FromSeconds(60)), "pipeline did not become idle");
            Ui.Invoke(() => 0);
        }

        public T RunOnUi<T>(Func<T> func) => Ui.Invoke(func);

        public void RunOnUi(Action action) => Ui.Invoke(() =>
        {
            action();
            return 0;
        });

        public void PostToUi(Action action) => Ui.Post(action);

        public void Dispose()
        {
            Pipeline.Dispose();
            Ui.Dispose();
            Database.Dispose();
            _dir.Dispose();
        }
    }
}
