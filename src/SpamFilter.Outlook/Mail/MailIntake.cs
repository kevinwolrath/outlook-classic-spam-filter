using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SpamFilter.Core;
using SpamFilter.Core.Diagnostics;
using SpamFilter.Core.Processing;
using Ol = Microsoft.Office.Interop.Outlook;
using WinForms = System.Windows.Forms;

namespace SpamFilter.Outlook.Mail
{
    /// <summary>A monitored IMAP account and the COM references that must stay alive for its events to fire.</summary>
    internal sealed class MonitoredAccount
    {
        public string StoreId;
        public string DisplayName;
        public Ol.MAPIFolder Inbox;
        public Ol.Items InboxItems;
        public Ol.ItemsEvents_ItemAddEventHandler Handler;

        public string InboxEntryId;
    }

    /// <summary>
    /// Discovers IMAP accounts and feeds new messages into the pipeline from several independent sources so no single
    /// Outlook event is relied upon: Items.ItemAdd per inbox, Application.NewMailEx, end of each Send/Receive
    /// synchronisation and a periodic bounded reconciliation scan. Event handlers only record EntryIDs; extraction runs
    /// in small batches from a UI timer so Outlook stays responsive during bulk synchronisation.
    /// </summary>
    internal sealed class MailIntake : IDisposable
    {
        private const int DrainBatchSize = 15;
        private const int MaxPending = 20000;

        private readonly Ol.Application _application;
        private readonly Func<ProcessingPipeline> _pipeline;
        private readonly Func<ReconciliationPlanner> _planner;
        private readonly Func<FilterSettings> _settings;
        private readonly IDiagnosticLog _log;
        private readonly List<MonitoredAccount> _accounts = new List<MonitoredAccount>();
        private readonly Queue<(string StoreId, string EntryId)> _pending = new Queue<(string, string)>();
        private readonly HashSet<string> _pendingIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<Ol.SyncObject> _syncObjects = new List<Ol.SyncObject>();
        private readonly WinForms.Timer _drainTimer = new WinForms.Timer { Interval = 250 };
        private readonly WinForms.Timer _scanTimer = new WinForms.Timer();
        private readonly WinForms.Timer _deferredScanTimer = new WinForms.Timer { Interval = 20000 };
        private Ol.Stores _stores;
        private bool _disposed;

        public MailIntake(Ol.Application application, Func<ProcessingPipeline> pipeline, Func<ReconciliationPlanner> planner, Func<FilterSettings> settings, IDiagnosticLog log)
        {
            _application = application;
            _pipeline = pipeline;
            _planner = planner;
            _settings = settings;
            _log = log;
            _drainTimer.Tick += (s, e) => Drain();
            _scanTimer.Tick += (s, e) => SafeReconcile("timer");
            _deferredScanTimer.Tick += (s, e) =>
            {
                _deferredScanTimer.Stop();
                SafeReconcile("deferred");
            };
        }

        /// <summary>When set, event sources are ignored (used by integration tests to simulate missed events).</summary>
        public bool EventsSuspended { get; set; }

        public int PendingCount => _pending.Count;

        public IReadOnlyList<MonitoredAccount> Accounts => _accounts;

        public void Start()
        {
            DiscoverAccounts();
            try
            {
                ((Ol.ApplicationEvents_11_Event)_application).NewMailEx += OnNewMailEx;
            }
            catch (Exception ex)
            {
                _log.Write(DiagnosticLevel.Error, "NewMailExHookFailed", ex.GetType().Name);
            }
            HookSyncObjects();
            try
            {
                _stores = _application.Session.Stores;
                _stores.StoreAdd += OnStoreAdded;
            }
            catch (Exception ex)
            {
                _log.Write(DiagnosticLevel.Error, "StoresHookFailed", ex.GetType().Name);
            }
            _drainTimer.Start();
            ApplySettings();
            _deferredScanTimer.Start();
        }

        public void ApplySettings()
        {
            var minutes = Math.Max(1, _settings().ReconciliationIntervalMinutes);
            _scanTimer.Interval = (int)Math.Min(int.MaxValue, TimeSpan.FromMinutes(minutes).TotalMilliseconds);
            _scanTimer.Stop();
            _scanTimer.Start();
        }

        /// <summary>(Re)builds the list of monitored IMAP accounts. Safe to call repeatedly.</summary>
        public void DiscoverAccounts()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            Ol.Accounts accounts = null;
            try
            {
                accounts = _application.Session.Accounts;
                for (var i = 1; i <= accounts.Count; i++)
                {
                    Ol.Account account = null;
                    Ol.Store store = null;
                    try
                    {
                        account = accounts[i];
                        if (account.AccountType != Ol.OlAccountType.olImap) continue;
                        store = account.DeliveryStore;
                        if (store == null) continue;
                        var storeId = store.StoreID;
                        seen.Add(storeId);
                        if (_accounts.Any(a => a.StoreId == storeId)) continue;
                        var monitored = new MonitoredAccount
                        {
                            StoreId = storeId,
                            DisplayName = SafeName(account),
                            Inbox = store.GetDefaultFolder(Ol.OlDefaultFolders.olFolderInbox),
                        };
                        monitored.InboxEntryId = monitored.Inbox.EntryID;
                        monitored.InboxItems = monitored.Inbox.Items;
                        var captured = monitored;
                        monitored.Handler = item => OnItemAdd(captured, item);
                        monitored.InboxItems.ItemAdd += monitored.Handler;
                        _accounts.Add(monitored);
                        _log.Write(DiagnosticLevel.Info, "AccountMonitored", Redact.Key(storeId));
                    }
                    catch (Exception ex)
                    {
                        _log.Write(DiagnosticLevel.Error, "AccountDiscoveryFailed", ex.GetType().Name);
                    }
                    finally
                    {
                        ComRelease.Release(store);
                        ComRelease.Release(account);
                    }
                }
            }
            catch (Exception ex)
            {
                _log.Write(DiagnosticLevel.Error, "AccountEnumerationFailed", ex.GetType().Name);
                return;
            }
            finally
            {
                ComRelease.Release(accounts);
            }
            foreach (var gone in _accounts.Where(a => !seen.Contains(a.StoreId)).ToList())
            {
                Unhook(gone);
                _accounts.Remove(gone);
            }
        }

        private static string SafeName(Ol.Account account)
        {
            try
            {
                return string.IsNullOrEmpty(account.SmtpAddress) ? account.DisplayName : account.DisplayName + " (" + account.SmtpAddress + ")";
            }
            catch (Exception)
            {
                return account.DisplayName;
            }
        }

        private void HookSyncObjects()
        {
            Ol.SyncObjects syncObjects = null;
            try
            {
                syncObjects = _application.Session.SyncObjects;
                for (var i = 1; i <= syncObjects.Count; i++)
                {
                    var sync = syncObjects[i];
                    sync.SyncEnd += OnSyncEnd;
                    _syncObjects.Add(sync);
                }
            }
            catch (Exception ex)
            {
                _log.Write(DiagnosticLevel.Error, "SyncHookFailed", ex.GetType().Name);
            }
            finally
            {
                ComRelease.Release(syncObjects);
            }
        }

        private void OnSyncEnd()
        {
            // A Send/Receive (including reconnecting after working offline) finished: look for anything missed.
            if (_disposed) return;
            _deferredScanTimer.Stop();
            _deferredScanTimer.Interval = 5000;
            _deferredScanTimer.Start();
        }

        private void OnStoreAdded(Ol.Store store)
        {
            ComRelease.Release(store);
            if (_disposed) return;
            DiscoverAccounts();
        }

        private void OnItemAdd(MonitoredAccount account, object item)
        {
            try
            {
                if (EventsSuspended || _disposed) return;
                if (item is Ol.MailItem mail) AddPending(account.StoreId, mail.EntryID);
            }
            catch (Exception ex)
            {
                _log.Write(DiagnosticLevel.Error, "ItemAddFailed", ex.GetType().Name);
            }
            finally
            {
                ComRelease.Release(item);
            }
        }

        private void OnNewMailEx(string entryIdCollection)
        {
            if (EventsSuspended || _disposed || string.IsNullOrEmpty(entryIdCollection)) return;
            foreach (var entryId in entryIdCollection.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                object item = null;
                Ol.MAPIFolder parent = null;
                try
                {
                    item = _application.Session.GetItemFromID(entryId.Trim());
                    if (!(item is Ol.MailItem mail)) continue;
                    parent = mail.Parent as Ol.MAPIFolder;
                    var account = _accounts.FirstOrDefault(a => parent != null && a.StoreId == parent.StoreID && a.InboxEntryId == parent.EntryID);
                    if (account != null) AddPending(account.StoreId, mail.EntryID);
                }
                catch (Exception ex)
                {
                    _log.Write(DiagnosticLevel.Debug, "NewMailExItemSkipped", ex.GetType().Name);
                }
                finally
                {
                    ComRelease.Release(parent);
                    ComRelease.Release(item);
                }
            }
        }

        private void AddPending(string storeId, string entryId)
        {
            if (string.IsNullOrEmpty(entryId) || _pending.Count >= MaxPending) return;
            if (_pendingIds.Add(storeId + "|" + entryId)) _pending.Enqueue((storeId, entryId));
        }

        /// <summary>Extracts a small batch of pending messages and hands them to the pipeline (UI thread).</summary>
        public void Drain()
        {
            if (_disposed) return;
            var pipeline = _pipeline();
            if (pipeline == null) return;
            for (var n = 0; n < DrainBatchSize && _pending.Count > 0; n++)
            {
                var (storeId, entryId) = _pending.Dequeue();
                _pendingIds.Remove(storeId + "|" + entryId);
                object item = null;
                try
                {
                    item = _application.Session.GetItemFromID(entryId, storeId);
                    if (!(item is Ol.MailItem mail)) continue;
                    var account = _accounts.FirstOrDefault(a => a.StoreId == storeId);
                    var snapshot = MessageExtractor.Snapshot(mail, account?.DisplayName ?? string.Empty);
                    var result = pipeline.Enqueue(snapshot);
                    _log.Write(DiagnosticLevel.Debug, "Enqueued", Redact.Key(snapshot.MessageKey) + " " + result);
                }
                catch (Exception ex)
                {
                    // The item may have been moved or deleted by the user meanwhile; reconciliation will see it again if needed.
                    _log.Write(DiagnosticLevel.Debug, "ExtractFailed", ex.GetType().Name);
                }
                finally
                {
                    ComRelease.Release(item);
                }
            }
        }

        private void SafeReconcile(string trigger)
        {
            try
            {
                var queued = Reconcile(null, null);
                _log.Write(DiagnosticLevel.Info, "Reconciliation", trigger + " queued " + queued);
            }
            catch (Exception ex)
            {
                _log.Write(DiagnosticLevel.Error, "ReconciliationFailed", ex.GetType().Name);
            }
        }

        /// <summary>
        /// Bounded scan of each monitored inbox for messages no event delivered. Returns how many were queued.
        /// </summary>
        public int Reconcile(int? lookbackHoursOverride, int? batchOverride)
        {
            if (_disposed) return 0;
            DiscoverAccounts();
            var settings = _settings();
            if (!settings.AutoFilteringEnabled) return 0;
            var planner = _planner();
            if (planner == null) return 0;
            var lookback = TimeSpan.FromHours(lookbackHoursOverride ?? settings.ReconciliationLookbackHours);
            var batch = batchOverride ?? settings.ReconciliationBatchSize;
            var queued = 0;
            foreach (var account in _accounts)
            {
                if (!settings.IsStoreEnabled(account.StoreId)) continue;
                var candidates = ScanInbox(account, DateTime.Now - lookback, batch * 5);
                var keyed = candidates.Where(c => c.Key != null).ToList();
                var selected = new HashSet<string>(planner.SelectUnprocessed(keyed.Select(c => c.Key), batch), StringComparer.Ordinal);
                foreach (var candidate in keyed.Where(c => selected.Contains(c.Key)))
                {
                    AddPending(account.StoreId, candidate.EntryId);
                    queued++;
                }
                // Messages without a Message-ID are keyed by content after extraction; the pipeline deduplicates them.
                foreach (var candidate in candidates.Where(c => c.Key == null).Take(20))
                {
                    AddPending(account.StoreId, candidate.EntryId);
                    queued++;
                }
            }
            return queued;
        }

        private sealed class Candidate
        {
            public string EntryId;
            public string Key;
        }

        private List<Candidate> ScanInbox(MonitoredAccount account, DateTime since, int maxRows)
        {
            var list = new List<Candidate>();
            Ol.Table table = null;
            Ol.Columns columns = null;
            try
            {
                var filter = "[ReceivedTime] >= '" + since.ToString("g", CultureInfo.CurrentCulture) + "'";
                try
                {
                    table = account.Inbox.GetTable(filter, Ol.OlTableContents.olUserItems);
                }
                catch (Exception)
                {
                    table = account.Inbox.GetTable(Type.Missing, Ol.OlTableContents.olUserItems);
                }
                columns = table.Columns;
                columns.RemoveAll();
                columns.Add("EntryID");
                columns.Add("MessageClass");
                columns.Add(OutlookProps.InternetMessageId);
                table.Sort("[ReceivedTime]", true);
                while (!table.EndOfTable && list.Count < maxRows)
                {
                    var row = table.GetNextRow();
                    try
                    {
                        var messageClass = row[2] as string ?? string.Empty;
                        if (!messageClass.StartsWith("IPM.Note", StringComparison.OrdinalIgnoreCase)) continue;
                        var mid = row[3] as string;
                        list.Add(new Candidate
                        {
                            EntryId = row[1] as string,
                            Key = string.IsNullOrWhiteSpace(mid) ? null : MessageKey.FromMessageId(mid, account.StoreId),
                        });
                    }
                    finally
                    {
                        ComRelease.Release(row);
                    }
                }
            }
            catch (Exception ex)
            {
                _log.Write(DiagnosticLevel.Error, "InboxScanFailed", Redact.Key(account.StoreId) + " " + ex.GetType().Name);
            }
            finally
            {
                ComRelease.Release(columns);
                ComRelease.Release(table);
            }
            return list;
        }

        private static void Unhook(MonitoredAccount account)
        {
            try
            {
                if (account.InboxItems != null && account.Handler != null) account.InboxItems.ItemAdd -= account.Handler;
            }
            catch (Exception)
            {
            }
            ComRelease.Release(account.InboxItems);
            ComRelease.Release(account.Inbox);
            account.InboxItems = null;
            account.Inbox = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _drainTimer.Stop();
            _scanTimer.Stop();
            _deferredScanTimer.Stop();
            _drainTimer.Dispose();
            _scanTimer.Dispose();
            _deferredScanTimer.Dispose();
            try
            {
                ((Ol.ApplicationEvents_11_Event)_application).NewMailEx -= OnNewMailEx;
            }
            catch (Exception)
            {
            }
            foreach (var sync in _syncObjects)
            {
                try
                {
                    sync.SyncEnd -= OnSyncEnd;
                }
                catch (Exception)
                {
                }
                ComRelease.Release(sync);
            }
            _syncObjects.Clear();
            try
            {
                if (_stores != null) _stores.StoreAdd -= OnStoreAdded;
            }
            catch (Exception)
            {
            }
            ComRelease.Release(_stores);
            foreach (var account in _accounts) Unhook(account);
            _accounts.Clear();
            _pending.Clear();
            _pendingIds.Clear();
        }
    }
}
