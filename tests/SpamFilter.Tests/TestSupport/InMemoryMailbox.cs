using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SpamFilter.Core;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Mime;
using SpamFilter.Core.Model;
using SpamFilter.Core.Processing;

namespace SpamFilter.Tests.TestSupport
{
    /// <summary>
    /// Test simulation of Outlook mail stores for component tests. It behaves like IMAP folders in Outlook: a move
    /// assigns a new EntryID, cross-store moves are physically possible (so the pipeline must refuse them itself) and
    /// there is deliberately no delete operation. Real Outlook behaviour is verified by SpamFilter.Outlook.IntegrationTests.
    /// </summary>
    public sealed class InMemoryMailbox : IMailboxActions
    {
        private sealed class Folder
        {
            public string StoreId;
            public string Id;
            public string Path;
        }

        private sealed class Message
        {
            public string Key;
            public string Raw;
            public string StoreId;
            public string FolderId;
            public string EntryId;
            public bool Flagged;
            public string AccountName;
        }

        private readonly object _gate = new object();
        private readonly Dictionary<string, Folder> _folders = new Dictionary<string, Folder>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _junk = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _inbox = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _accounts = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly List<Message> _messages = new List<Message>();
        private readonly List<int> _moveThreads = new List<int>();
        private int _sequence;

        public int FailNextMoves { get; set; }

        public int DeleteCount => 0;

        public IReadOnlyList<int> MoveThreadIds
        {
            get
            {
                lock (_gate) return _moveThreads.ToList();
            }
        }

        public int TotalMessageCount
        {
            get
            {
                lock (_gate) return _messages.Count;
            }
        }

        public void AddStore(string storeId, string accountName)
        {
            lock (_gate)
            {
                _accounts[storeId] = accountName;
                _inbox[storeId] = AddFolderLocked(storeId, "Inbox");
                _junk[storeId] = AddFolderLocked(storeId, "Junk");
            }
        }

        public string AddFolder(string storeId, string name)
        {
            lock (_gate) return AddFolderLocked(storeId, name);
        }

        private string AddFolderLocked(string storeId, string name)
        {
            var id = storeId + "/FOLDER-" + (++_sequence) + "-" + name.ToUpperInvariant().Replace(' ', '-');
            _folders[id] = new Folder { StoreId = storeId, Id = id, Path = "\\\\" + _accounts[storeId] + "\\" + name };
            return id;
        }

        public void RemoveJunkFolder(string storeId)
        {
            lock (_gate)
            {
                _folders.Remove(_junk[storeId]);
                _junk.Remove(storeId);
            }
        }

        public string InboxFolderId(string storeId) => _inbox[storeId];

        public string JunkFolderId(string storeId) => _junk[storeId];

        public MessageSnapshot Deliver(string storeId, string raw, string folderId = null)
        {
            lock (_gate)
            {
                var message = new Message
                {
                    Raw = raw,
                    StoreId = storeId,
                    FolderId = folderId ?? _inbox[storeId],
                    EntryId = NewEntryId(),
                    AccountName = _accounts[storeId],
                };
                var parsed = MimeMessageParser.Parse(raw);
                message.Key = MessageKey.Compute(parsed, storeId);
                if (_messages.Any(m => m.Key == message.Key)) throw new InvalidOperationException("Fixture delivered twice; use a unique suffix.");
                _messages.Add(message);
                return ToSnapshot(message, parsed);
            }
        }

        private string NewEntryId() => "ENTRY-" + Guid.NewGuid().ToString("N");

        private Message ByKey(string key)
        {
            lock (_gate) return _messages.Single(m => m.Key == key);
        }

        private MessageSnapshot ToSnapshot(Message m, EmailMessage parsed = null) =>
            new MessageSnapshot(m.Key, new MessageLocator(m.StoreId, m.FolderId, m.EntryId), m.AccountName,
                _folders.TryGetValue(m.FolderId, out var f) ? f.Path : string.Empty, DateTimeOffset.UtcNow, parsed ?? MimeMessageParser.Parse(m.Raw));

        public MessageSnapshot Snapshot(string key)
        {
            lock (_gate) return ToSnapshot(ByKey(key));
        }

        public MessageSnapshot SimulateResync(string key)
        {
            lock (_gate)
            {
                var m = ByKey(key);
                m.EntryId = NewEntryId();
                return ToSnapshot(m);
            }
        }

        public IReadOnlyList<MessageSnapshot> ListSnapshots(string storeId, string folderId)
        {
            lock (_gate) return _messages.Where(m => m.StoreId == storeId && m.FolderId == folderId).Select(m => ToSnapshot(m)).ToList();
        }

        public string FolderIdOf(string key) => ByKey(key).FolderId;

        public string StoreIdOf(string key) => ByKey(key).StoreId;

        public string ContentOf(string key) => ByKey(key).Raw;

        public bool IsFlaggedForReview(string key) => ByKey(key).Flagged;

        public FolderRef FindFolder(string folderId)
        {
            lock (_gate) return folderId != null && _folders.TryGetValue(folderId, out var f) ? new FolderRef(f.StoreId, f.Id, f.Path) : null;
        }

        public FolderRef GetDefaultJunkFolder(string storeId)
        {
            lock (_gate) return _junk.TryGetValue(storeId, out var id) ? FindFolder(id) : null;
        }

        public FolderRef GetDefaultInboxFolder(string storeId)
        {
            lock (_gate) return _inbox.TryGetValue(storeId, out var id) ? FindFolder(id) : null;
        }

        public MessageLocator MoveMessage(MessageLocator message, FolderRef target)
        {
            lock (_gate)
            {
                _moveThreads.Add(Environment.CurrentManagedThreadId);
                if (FailNextMoves > 0)
                {
                    FailNextMoves--;
                    throw new IOException("Simulated IMAP server error during move.");
                }
                var m = _messages.SingleOrDefault(x => x.StoreId == message.StoreId && x.EntryId == message.EntryId)
                        ?? throw new InvalidOperationException("Message not found.");
                if (!_folders.ContainsKey(target.FolderId)) throw new InvalidOperationException("Target folder not found.");
                m.StoreId = target.StoreId;
                m.FolderId = target.FolderId;
                m.EntryId = NewEntryId();
                return new MessageLocator(m.StoreId, m.FolderId, m.EntryId);
            }
        }

        public void FlagForReview(MessageLocator message, ClassificationResult result)
        {
            lock (_gate)
            {
                var m = _messages.Single(x => x.StoreId == message.StoreId && x.EntryId == message.EntryId);
                m.Flagged = true;
            }
        }

        public EmailMessage LoadMessage(MessageLocator message)
        {
            lock (_gate)
            {
                var m = _messages.SingleOrDefault(x => x.StoreId == message.StoreId && x.EntryId == message.EntryId);
                return m == null ? null : MimeMessageParser.Parse(m.Raw);
            }
        }
    }
}
