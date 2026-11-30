using System;
using System.Collections.Generic;
using System.Linq;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Model;
using SpamFilter.Core.Processing;
using Ol = Microsoft.Office.Interop.Outlook;

namespace SpamFilter.Outlook.Mail
{
    /// <summary>
    /// <see cref="IMailboxActions"/> over the Outlook Object Model. Every member must run on Outlook's UI thread
    /// (guaranteed by the pipeline's dispatcher). Messages are only ever moved, never copied or deleted, and never
    /// across stores (accounts).
    /// </summary>
    internal sealed class OutlookMailbox : IMailboxActions
    {
        private static readonly string[] JunkNames =
        {
            "Junk", "Junk E-mail", "Junk Email", "Junk Mail", "Spam", "Bulk Mail", "Junk-E-Mail", "Spam-E-Mail", "Junk-E-mail",
            "Courrier indésirable", "Posta indesiderata", "Correo no deseado", "Ongewenste e-mail", "Skräppost", "Uønsket e-post",
            "Roskaposti", "Lixo Eletrônico", "Lixo Eletrónico", "Wiadomości-śmieci", "Spam-Mail",
        };

        private readonly Ol.Application _application;

        public OutlookMailbox(Ol.Application application)
        {
            _application = application ?? throw new ArgumentNullException(nameof(application));
        }

        private Ol.NameSpace Session => _application.Session;

        public FolderRef FindFolder(string folderId)
        {
            if (string.IsNullOrEmpty(folderId)) return null;
            Ol.MAPIFolder folder = null;
            try
            {
                folder = Session.GetFolderFromID(folderId);
                return ToRef(folder);
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                ComRelease.Release(folder);
            }
        }

        public FolderRef GetDefaultJunkFolder(string storeId)
        {
            var store = FindStore(storeId);
            if (store == null) return null;
            Ol.MAPIFolder junk = null;
            try
            {
                junk = FindJunkFolder(store);
                return junk == null ? null : ToRef(junk);
            }
            finally
            {
                ComRelease.Release(junk);
                ComRelease.Release(store);
            }
        }

        public FolderRef GetDefaultInboxFolder(string storeId)
        {
            var store = FindStore(storeId);
            if (store == null) return null;
            Ol.MAPIFolder inbox = null;
            try
            {
                inbox = store.GetDefaultFolder(Ol.OlDefaultFolders.olFolderInbox);
                return ToRef(inbox);
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                ComRelease.Release(inbox);
                ComRelease.Release(store);
            }
        }

        public MessageLocator MoveMessage(MessageLocator message, FolderRef target)
        {
            if (message == null) throw new ArgumentNullException(nameof(message));
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (!string.Equals(message.StoreId, target.StoreId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Refusing to move a message into another account.");
            }
            object item = null;
            Ol.MAPIFolder folder = null;
            object moved = null;
            try
            {
                item = Session.GetItemFromID(message.EntryId, message.StoreId);
                folder = Session.GetFolderFromID(target.FolderId, target.StoreId);
                if (!string.Equals(folder.StoreID, message.StoreId, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("Refusing to move a message into another account.");
                }
                switch (item)
                {
                    case Ol.MailItem mail:
                        moved = mail.Move(folder);
                        return new MessageLocator(target.StoreId, target.FolderId, ((Ol.MailItem)moved).EntryID);
                    case Ol.ReportItem report:
                        moved = report.Move(folder);
                        return new MessageLocator(target.StoreId, target.FolderId, ((Ol.ReportItem)moved).EntryID);
                    default:
                        throw new InvalidOperationException("Only e-mail messages are moved by the spam filter.");
                }
            }
            finally
            {
                ComRelease.Release(moved);
                ComRelease.Release(folder);
                ComRelease.Release(item);
            }
        }

        public void FlagForReview(MessageLocator message, ClassificationResult result)
        {
            object item = null;
            try
            {
                EnsureReviewCategory();
                item = Session.GetItemFromID(message.EntryId, message.StoreId);
                if (item is Ol.MailItem mail)
                {
                    var categories = (mail.Categories ?? string.Empty).Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(c => c.Trim()).ToList();
                    if (categories.Contains(OutlookProps.ReviewCategory)) return;
                    categories.Add(OutlookProps.ReviewCategory);
                    mail.Categories = string.Join(", ", categories);
                    mail.Save();
                }
            }
            finally
            {
                ComRelease.Release(item);
            }
        }

        public EmailMessage LoadMessage(MessageLocator message)
        {
            object item = null;
            try
            {
                item = Session.GetItemFromID(message.EntryId, message.StoreId);
                return item is Ol.MailItem mail ? MessageExtractor.Extract(mail) : null;
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                ComRelease.Release(item);
            }
        }

        private void EnsureReviewCategory()
        {
            Ol.Categories categories = null;
            try
            {
                categories = Session.Categories;
                for (var i = 1; i <= categories.Count; i++)
                {
                    var c = categories[i];
                    var found = c.Name == OutlookProps.ReviewCategory;
                    ComRelease.Release(c);
                    if (found) return;
                }
                categories.Add(OutlookProps.ReviewCategory, Ol.OlCategoryColor.olCategoryColorOrange);
            }
            catch (Exception)
            {
                // A missing master category only affects its colour.
            }
            finally
            {
                ComRelease.Release(categories);
            }
        }

        public Ol.Store FindStore(string storeId)
        {
            if (string.IsNullOrEmpty(storeId)) return null;
            Ol.Stores stores = null;
            try
            {
                stores = Session.Stores;
                for (var i = 1; i <= stores.Count; i++)
                {
                    var store = stores[i];
                    if (string.Equals(store.StoreID, storeId, StringComparison.Ordinal)) return store;
                    ComRelease.Release(store);
                }
                return null;
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                ComRelease.Release(stores);
            }
        }

        /// <summary>Finds the account's server-side junk folder (default junk folder or a well-known name, up to two levels deep).</summary>
        public static Ol.MAPIFolder FindJunkFolder(Ol.Store store)
        {
            try
            {
                var junk = store.GetDefaultFolder(Ol.OlDefaultFolders.olFolderJunk);
                if (junk != null) return junk;
            }
            catch (Exception)
            {
                // IMAP stores often have no mapped default junk folder.
            }
            Ol.MAPIFolder root = null;
            try
            {
                root = store.GetRootFolder();
                return FindByName(root, 0);
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                ComRelease.Release(root);
            }
        }

        private static Ol.MAPIFolder FindByName(Ol.MAPIFolder parent, int depth)
        {
            Ol.Folders folders = null;
            var candidates = new List<Ol.MAPIFolder>();
            try
            {
                folders = parent.Folders;
                for (var i = 1; i <= folders.Count; i++) candidates.Add(folders[i]);
                foreach (var name in JunkNames)
                {
                    var match = candidates.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                    {
                        candidates.Remove(match);
                        return match;
                    }
                }
                if (depth < 1)
                {
                    foreach (var child in candidates)
                    {
                        var found = FindByName(child, depth + 1);
                        if (found != null) return found;
                    }
                }
                return null;
            }
            finally
            {
                foreach (var f in candidates) ComRelease.Release(f);
                ComRelease.Release(folders);
            }
        }

        public static FolderRef ToRef(Ol.MAPIFolder folder) =>
            folder == null ? null : new FolderRef(folder.StoreID, folder.EntryID, folder.FolderPath);
    }
}
