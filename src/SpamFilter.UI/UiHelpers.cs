using System;
using System.Windows;
using System.Windows.Interop;

namespace SpamFilter.UI
{
    public static class UiHelpers
    {
        public static ResourceDictionary LoadTheme() =>
            (ResourceDictionary)Application.LoadComponent(new Uri("/SpamFilter.UI;component/Theme.xaml", UriKind.Relative));

        /// <summary>Parents a WPF window to an Outlook (Win32) window so it stays on top of Outlook and is modal to it.</summary>
        public static void SetOwner(Window window, IntPtr ownerHandle)
        {
            if (ownerHandle != IntPtr.Zero) new WindowInteropHelper(window).Owner = ownerHandle;
            else window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        public static void ShowError(Window owner, string action, Exception error)
        {
            MessageBox.Show(owner, action + " failed:\n\n" + error.Message, "Spam Filter", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        public static bool Confirm(Window owner, string question) =>
            MessageBox.Show(owner, question, "Spam Filter", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

        public static void Info(Window owner, string message) =>
            MessageBox.Show(owner, message, "Spam Filter", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
