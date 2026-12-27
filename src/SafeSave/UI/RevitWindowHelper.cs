using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Autodesk.Revit.UI;

namespace SafeSave.UI
{
    /// <summary>
    /// Owners windows on Revit's main window so dialogs centre on Revit.
    ///
    /// v1.0.5 crash fix: the owner handle must come from
    /// <see cref="UIApplication.MainWindowHandle"/> (Revit's own main frame),
    /// NOT from Process.GetCurrentProcess().MainWindowHandle, which can
    /// return the splash / licensing window or another process window.
    /// Handing WPF a window owned by the wrong (or a dead) HWND can crash
    /// Revit natively inside ShowDialog ("unrecoverable error" + CER report).
    /// The handle is validated with IsWindow; if it is not usable the dialog
    /// simply shows unowned, centred on screen.
    /// </summary>
    public static class RevitWindowHelper
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool IsWindow(IntPtr hWnd);

        public static IntPtr GetOwnerHandle(UIApplication uiApp)
        {
            try
            {
                IntPtr handle = uiApp != null ? uiApp.MainWindowHandle : IntPtr.Zero;
                if (handle != IntPtr.Zero && IsWindow(handle))
                {
                    return handle;
                }
            }
            catch
            {
                // Fall through to unowned.
            }
            return IntPtr.Zero;
        }

        public static void SetOwner(Window window, UIApplication uiApp)
        {
            if (window == null) return;
            try
            {
                IntPtr handle = GetOwnerHandle(uiApp);
                if (handle != IntPtr.Zero)
                {
                    WindowInteropHelper helper = new WindowInteropHelper(window);
                    helper.Owner = handle;
                    window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                    return;
                }
            }
            catch
            {
                // Centre-on-screen fallback is fine.
            }
            try
            {
                window.Owner = null;
                window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            catch
            {
            }
        }

        /// <summary>Show a dialog; returns DialogResult as a nullable bool (Esc = null).</summary>
        public static bool? ShowDialog(Window window, UIApplication uiApp)
        {
            SetOwner(window, uiApp);
            try
            {
                return window.ShowDialog();
            }
            catch (Win32Exception)
            {
                // Owner handle went away (Revit closing); show unowned.
                try
                {
                    window.Owner = null;
                    window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                }
                catch
                {
                }
                try
                {
                    return window.ShowDialog();
                }
                catch
                {
                    return null;
                }
            }
        }
    }
}
