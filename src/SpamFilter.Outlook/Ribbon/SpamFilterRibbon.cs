using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Diagnostics;
using SpamFilter.Core.Processing;
using SpamFilter.Core.Training;
using SpamFilter.Outlook.Mail;
using SpamFilter.UI;
using Office = Microsoft.Office.Core;
using Ol = Microsoft.Office.Interop.Outlook;
using WinForms = System.Windows.Forms;

namespace SpamFilter.Outlook.Ribbon
{
    /// <summary>
    /// Ribbon XML callbacks (Explorer "Spam Filter" group, mail context menus and the read-message inspector).
    /// Callbacks run on Outlook's UI thread; long work is awaited so Outlook stays responsive.
    /// </summary>
    [ComVisible(true)]
    public sealed class SpamFilterRibbon : Office.IRibbonExtensibility
    {
        private readonly Func<AddInController> _controller;
        private Office.IRibbonUI _ribbon;

        public SpamFilterRibbon(Func<AddInController> controller)
        {
            _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        }

        public string GetCustomUI(string ribbonID)
        {
            switch (ribbonID)
            {
                case "Microsoft.Outlook.Explorer":
                    return ReadResource("SpamFilter.Outlook.Ribbon.SpamFilterRibbon.xml");
                case "Microsoft.Outlook.Mail.Read":
                    return ReadResource("SpamFilter.Outlook.Ribbon.SpamFilterInspectorRibbon.xml");
                default:
                    return null;
            }
        }

        private static string ReadResource(string name)
        {
            using (var stream = typeof(SpamFilterRibbon).Assembly.GetManifestResourceStream(name))
            {
                if (stream == null) return null;
                using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
            }
        }

        public void OnRibbonLoad(Office.IRibbonUI ribbonUI)
        {
            _ribbon = ribbonUI;
            var controller = _controller();
            if (controller != null) controller.RibbonLoaded = true;
        }

        public void Invalidate() => _ribbon?.Invalidate();

        public object GetImage(Office.IRibbonControl control) => RibbonIcons.For(control.Id);

        public bool GetSelectionEnabled(Office.IRibbonControl control)
        {
            try
            {
                var explorer = _controller()?.Application.ActiveExplorer();
                if (explorer == null) return true;
                try
                {
                    return explorer.Selection.Count > 0;
                }
                finally
                {
                    ComRelease.Release(explorer);
                }
            }
            catch (Exception)
            {
                return true;
            }
        }

        public void OnMarkSpam(Office.IRibbonControl control) => RunFeedback(control, TrainingLabel.Spam, null);

        public void OnNotSpam(Office.IRibbonControl control) => RunFeedback(control, TrainingLabel.Legitimate, null);

        public void OnBlockSender(Office.IRibbonControl control) => RunFeedback(control, TrainingLabel.Spam, ListKind.Block);

        public void OnTrustSender(Office.IRibbonControl control) => RunFeedback(control, TrainingLabel.Legitimate, ListKind.Allow);

        public void OnScanInbox(Office.IRibbonControl control)
        {
            WithController(controller =>
            {
                var queued = controller.ScanInboxes();
                Notify(controller, queued == 0
                    ? "All recent inbox messages have already been checked."
                    : queued + " message(s) are being checked in the background." + (controller.GetSettings().AuditOnly ? " Audit-only mode is on: nothing will be moved." : string.Empty));
            });
        }

        public void OnTrainFromFolder(Office.IRibbonControl control)
        {
            WithController(controller =>
            {
                FolderRef initial = null;
                var explorer = controller.Application.ActiveExplorer();
                if (explorer != null)
                {
                    Ol.MAPIFolder folder = null;
                    try
                    {
                        folder = explorer.CurrentFolder;
                        initial = OutlookMailbox.ToRef(folder);
                    }
                    catch (Exception)
                    {
                    }
                    finally
                    {
                        ComRelease.Release(folder);
                        ComRelease.Release(explorer);
                    }
                }
                TrainFromFolderWindow.ShowFor(controller, OwnerWindow.HandleOf(controller.Application), initial);
            });
        }

        public void OnQuarantine(Office.IRibbonControl control) =>
            WithController(controller => QuarantineWindow.ShowFor(controller, OwnerWindow.HandleOf(controller.Application)));

        public void OnSettings(Office.IRibbonControl control) =>
            WithController(controller => SettingsWindow.ShowFor(controller, OwnerWindow.HandleOf(controller.Application)));

        public void OnStatistics(Office.IRibbonControl control) =>
            WithController(controller => StatisticsWindow.ShowFor(controller, OwnerWindow.HandleOf(controller.Application)));

        private void WithController(Action<AddInController> action)
        {
            var controller = _controller();
            if (controller == null || !controller.IsStarted)
            {
                WinForms.MessageBox.Show("The spam filter could not start: " + (controller?.StartupError ?? "unknown error") + "\n\nSee the log folder under %LOCALAPPDATA%\\SpamFilter\\logs.",
                    "Spam Filter", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Warning);
                return;
            }
            try
            {
                action(controller);
            }
            catch (Exception ex)
            {
                controller.Log.Write(SpamFilter.Core.DiagnosticLevel.Error, "RibbonActionFailed", ex.GetType().Name);
                WinForms.MessageBox.Show("The action failed: " + ex.Message, "Spam Filter", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Error);
            }
        }

        private void RunFeedback(Office.IRibbonControl control, TrainingLabel label, ListKind? listKind)
        {
            WithController(controller =>
            {
                var items = SelectedItems(control, controller.Application);
                List<MessageSnapshot> snapshots;
                try
                {
                    snapshots = controller.SnapshotItems(items);
                }
                finally
                {
                    foreach (var item in items) ComRelease.Release(item);
                }
                if (snapshots.Count == 0)
                {
                    Notify(controller, "Select one or more e-mail messages first.");
                    return;
                }
                var listed = 0;
                if (listKind.HasValue)
                {
                    foreach (var address in snapshots.Select(s => s.Message.From).Where(a => a != null && a.IsValid).Select(a => a.Address.ToLowerInvariant()).Distinct())
                    {
                        controller.Lists.Remove(address, listKind.Value == ListKind.Allow ? ListKind.Block : ListKind.Allow);
                        if (controller.Lists.Add(address, listKind.Value)) listed++;
                    }
                }
                _ = FinishFeedbackAsync(controller, snapshots, label, listKind, listed);
            });
        }

        private static async Task FinishFeedbackAsync(AddInController controller, List<MessageSnapshot> snapshots, TrainingLabel label, ListKind? listKind, int listed)
        {
            try
            {
                var message = await controller.ApplyFeedbackAsync(snapshots, label, moveSpam: true).ConfigureAwait(true);
                if (listKind.HasValue)
                {
                    message = (listKind == ListKind.Block ? "Blocked " : "Trusted ") + listed + " sender(s). " + message;
                }
                controller.Log.Write(SpamFilter.Core.DiagnosticLevel.Info, "Feedback", label + " x" + snapshots.Count);
                if (message.Contains("could not")) Notify(controller, message);
            }
            catch (Exception ex)
            {
                controller.Log.Write(SpamFilter.Core.DiagnosticLevel.Error, "FeedbackFailed", ex.GetType().Name);
                Notify(controller, "The action failed: " + ex.Message);
            }
        }

        private static void Notify(AddInController controller, string message) =>
            WinForms.MessageBox.Show(new OwnerWindow(OwnerWindow.HandleOf(controller.Application)), message, "Spam Filter", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Information);

        /// <summary>Messages the command applies to: the context-menu selection, the opened item or the explorer selection.</summary>
        private static List<object> SelectedItems(Office.IRibbonControl control, Ol.Application application)
        {
            var items = new List<object>();
            var context = control.Context;
            try
            {
                switch (context)
                {
                    case Ol.Selection selection:
                        for (var i = 1; i <= selection.Count; i++) items.Add(selection[i]);
                        return items;
                    case Ol.Inspector inspector:
                        items.Add(inspector.CurrentItem);
                        return items;
                    case Ol.Explorer explorer:
                        var explorerSelection = explorer.Selection;
                        for (var i = 1; i <= explorerSelection.Count; i++) items.Add(explorerSelection[i]);
                        ComRelease.Release(explorerSelection);
                        return items;
                }
                var active = application.ActiveExplorer();
                if (active != null)
                {
                    var activeSelection = active.Selection;
                    for (var i = 1; i <= activeSelection.Count; i++) items.Add(activeSelection[i]);
                    ComRelease.Release(activeSelection);
                    ComRelease.Release(active);
                }
            }
            catch (COMException)
            {
                // No selection available (e.g. a folder with no items).
            }
            return items;
        }
    }

    /// <summary>Win32 owner for dialogs, taken from the active Outlook window.</summary>
    internal sealed class OwnerWindow : WinForms.IWin32Window
    {
        public OwnerWindow(IntPtr handle)
        {
            Handle = handle;
        }

        public IntPtr Handle { get; }

        [ComImport]
        [Guid("00000114-0000-0000-C000-000000000046")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IOleWindow
        {
            void GetWindow(out IntPtr phwnd);

            void ContextSensitiveHelp([MarshalAs(UnmanagedType.Bool)] bool fEnterMode);
        }

        public static IntPtr HandleOf(Ol.Application application)
        {
            object window = null;
            try
            {
                window = application.ActiveWindow();
                if (window is IOleWindow oleWindow)
                {
                    oleWindow.GetWindow(out var hwnd);
                    return hwnd;
                }
            }
            catch (Exception)
            {
            }
            finally
            {
                ComRelease.Release(window);
            }
            return IntPtr.Zero;
        }
    }
}
