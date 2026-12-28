using System;
using System.Collections.Generic;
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

        // v1.0.6: our windows are shown MODELESS. Every Revit fatal crash so
        // far happened around a modal ShowDialog on the pilot machine
        // (first-run in v1.0.2; Settings in v1.0.4/v1.0.5), while modeless
        // windows (status pane, first-run prompt) work reliably. One open
        // instance per window type: re-clicking the ribbon/panel button
        // brings the existing window to the front instead of stacking copies.
        private static readonly Dictionary<Type, Window> OpenModelessByType =
            new Dictionary<Type, Window>();

        /// <summary>Show a window modeless (owned by Revit, centred). UI thread only.</summary>
        public static void ShowModeless(Window window, UIApplication uiApp)
        {
            if (window == null) return;
            Type key = window.GetType();
            Window existing;
            if (OpenModelessByType.TryGetValue(key, out existing) && existing != null)
            {
                try
                {
                    existing.Activate();
                    existing.Focus();
                    return;
                }
                catch
                {
                    // Fall through and show the new instance.
                }
            }
            SetOwner(window, uiApp);
            OpenModelessByType[key] = window;
            window.Closed += delegate(object sender, EventArgs e)
            {
                Window current;
                if (OpenModelessByType.TryGetValue(key, out current) &&
                    object.ReferenceEquals(current, window))
                {
                    OpenModelessByType.Remove(key);
                }
            };
            try
            {
                window.Show();
            }
            catch
            {
                // Never leave a window that failed to show registered as open:
                // the next click must create a fresh instance (v1.0.16).
                Window failed;
                if (OpenModelessByType.TryGetValue(key, out failed) &&
                    object.ReferenceEquals(failed, window))
                {
                    OpenModelessByType.Remove(key);
                }
                throw;
            }
        }

        /// <summary>Close every modeless window we opened. Called from
        /// App.OnShutdown so our windows die in a controlled way on the UI
        /// thread instead of being destroyed abruptly during Revit's own
        /// teardown (v1.0.18; pilot log: crash right after "SafeSave
        /// stopped", i.e. during exit).</summary>
        public static void CloseAllModeless()
        {
            List<Window> windows;
            lock (OpenModelessByType)
            {
                windows = new List<Window>(OpenModelessByType.Values);
                OpenModelessByType.Clear();
            }
            foreach (Window window in windows)
            {
                try { window.Close(); }
                catch { }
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
