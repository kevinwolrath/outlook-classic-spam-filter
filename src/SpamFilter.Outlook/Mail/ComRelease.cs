using System;
using System.Runtime.InteropServices;

namespace SpamFilter.Outlook.Mail
{
    internal static class ComRelease
    {
        /// <summary>Releases a COM reference promptly; Outlook limits concurrently open items during large scans.</summary>
        public static void Release(object comObject)
        {
            if (comObject == null || !Marshal.IsComObject(comObject)) return;
            try
            {
                Marshal.ReleaseComObject(comObject);
            }
            catch (ArgumentException)
            {
            }
        }
    }
}
