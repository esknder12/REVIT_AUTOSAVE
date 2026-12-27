using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;

namespace SafeSave.UI
{
    /// <summary>Owners windows on Revit's main window so dialogs centre on Revit.</summary>
    public static class RevitWindowHelper
    {
        public static void SetOwner(Window window)
        {
            if (window == null) return;
            try
            {
                IntPtr handle = Process.GetCurrentProcess().MainWindowHandle;
                if (handle != IntPtr.Zero)
                {
                    WindowInteropHelper helper = new WindowInteropHelper(window);
                    helper.Owner = handle;
                }
            }
            catch
            {
                // Centre-on-screen fallback is fine.
            }
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        /// <summary>Show a dialog; returns DialogResult as a nullable bool (Esc = null).</summary>
        public static bool? ShowDialog(Window window)
        {
            SetOwner(window);
            try
            {
                return window.ShowDialog();
            }
            catch (Win32Exception)
            {
                // Owner handle went away (Revit closing); show unowned.
                window.Owner = null;
                window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                return window.ShowDialog();
            }
        }
    }
}
