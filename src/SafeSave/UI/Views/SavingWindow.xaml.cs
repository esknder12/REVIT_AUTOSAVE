using System;
using System.ComponentModel;
using System.Windows;

namespace SafeSave.UI.Views
{
    /// <summary>
    /// The locking "Saving, please wait" window (380x180, no buttons, no close icon).
    ///
    /// It is shown MODELESS and the save runs immediately afterwards on the same
    /// UI thread: a modal ShowDialog here would deadlock, because the handler
    /// thread is the very thread that has to perform the save. Closing is blocked
    /// until <see cref="Finish"/> is called by the handler in a finally block, so
    /// the window always disappears by itself whether the save succeeded or failed.
    ///
    /// IMPORTANT (v1.0.3 freeze fix): never pump the WPF dispatcher here.
    /// Dispatcher.Invoke from inside Revit's ExternalEvent handler can deadlock
    /// or re-enter Revit API calls while a save is pending, which froze/crashed
    /// Revit 2025. UpdateLayout only forces this window's own layout pass.
    /// </summary>
    public partial class SavingWindow : Window
    {
        private bool _allowClose;

        public SavingWindow(string title, string body)
        {
            InitializeComponent();
            TitleText.Text = title ?? string.Empty;
            BodyText.Text = body ?? string.Empty;
        }

        public void ShowForSave()
        {
            Show();
            try
            {
                // Force our own layout so the window has its final size before
                // Revit's synchronous save takes the UI thread. Deliberately NO
                // Dispatcher.Invoke pump (see class remarks).
                UpdateLayout();
            }
            catch
            {
            }
        }

        public void Finish()
        {
            _allowClose = true;
            try { Close(); }
            catch { }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_allowClose)
            {
                e.Cancel = true;
            }
            base.OnClosing(e);
        }
    }
}
