using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;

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

        public void ShowAndPump()
        {
            Show();
            Activate();
            Focus();
            try
            {
                // Flush one render pass so the window is painted before Revit's
                // synchronous save freezes the UI thread.
                Dispatcher.Invoke(DispatcherPriority.Render, new Action(delegate { }));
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
