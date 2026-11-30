using System;
using SpamFilter.Outlook.Automation;
using SpamFilter.Outlook.Ribbon;

namespace SpamFilter.Outlook
{
    /// <summary>VSTO entry point. Keeps startup light and hands everything to <see cref="AddInController"/>.</summary>
    public partial class ThisAddIn
    {
        private AddInController _controller;
        private SpamFilterRibbon _ribbon;
        private SpamFilterAutomation _automation;

        private void ThisAddIn_Startup(object sender, EventArgs e)
        {
            _controller = new AddInController(Application);
            _controller.Start();
            // Outlook's fast shutdown skips the Shutdown event; Application.Quit is the reliable signal.
            ((Microsoft.Office.Interop.Outlook.ApplicationEvents_11_Event)Application).Quit += OnOutlookQuit;
        }

        private void OnOutlookQuit()
        {
            _controller?.Dispose();
        }

        private void ThisAddIn_Shutdown(object sender, EventArgs e)
        {
            _controller?.Dispose();
        }

        protected override Microsoft.Office.Core.IRibbonExtensibility CreateRibbonExtensibilityObject()
        {
            _ribbon = _ribbon ?? new SpamFilterRibbon(() => _controller);
            return _ribbon;
        }

        protected override object RequestComAddInAutomationService()
        {
            _automation = _automation ?? new SpamFilterAutomation(() => _controller);
            return _automation;
        }

        #region VSTO generated code

        private void InternalStartup()
        {
            Startup += ThisAddIn_Startup;
            Shutdown += ThisAddIn_Shutdown;
        }

        #endregion
    }
}
