using System;
using System.Windows;
using System.Windows.Input;

namespace SafeSave.UI.Views
{
    /// <summary>
    /// First-run setup (480x360). "Not now" marks the project decided-off;
    /// Esc closes without a decision so the prompt can appear again next time.
    ///
    /// Shown MODELESS (v1.0.3): it is launched from the ExternalEvent save
    /// handler, where a modal ShowDialog pumps a nested message loop on the
    /// Revit UI thread, can re-enter Revit API calls, and froze Revit 2025.
    /// The caller reads <see cref="WasStarted"/>/<see cref="WasNotNow"/> from
    /// the window's Closed event instead of a DialogResult.
    /// </summary>
    public partial class FirstRunWindow : Window
    {
        // v1.0.7: choices start at 1 minute (pilot request).
        private static readonly int[] IntervalChoices = { 1, 2, 5, 10, 15, 20, 30, 45, 60 };

        public FirstRunWindow(string projectName, string modelKindLabel, int defaultIntervalMinutes)
        {
            InitializeComponent();
            WasStarted = false;
            WasNotNow = false;
            SelectedIntervalMinutes = defaultIntervalMinutes;

            ProjectText.Text = projectName ?? string.Empty;
            ModelText.Text = modelKindLabel ?? string.Empty;

            int selectedIndex = 3; // 10 minutes (spec default)
            for (int i = 0; i < IntervalChoices.Length; i++)
            {
                IntervalCombo.Items.Add(IntervalChoices[i] + " min");
                if (IntervalChoices[i] == defaultIntervalMinutes)
                {
                    selectedIndex = i;
                }
            }
            IntervalCombo.SelectedIndex = selectedIndex;

            PreviewKeyDown += OnPreviewKeyDown;
        }

        /// <summary>True when the user clicked "Start auto-save".</summary>
        public bool WasStarted { get; private set; }

        /// <summary>True when the user clicked "Not now".</summary>
        public bool WasNotNow { get; private set; }

        public int SelectedIntervalMinutes { get; private set; }

        private void OnStartClick(object sender, RoutedEventArgs e)
        {
            int index = IntervalCombo.SelectedIndex;
            if (index >= 0 && index < IntervalChoices.Length)
            {
                SelectedIntervalMinutes = IntervalChoices[index];
            }
            WasStarted = true;
            Close();
        }

        private void OnNotNowClick(object sender, RoutedEventArgs e)
        {
            WasNotNow = true;
            Close();
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                // Close without a choice (not "decided"); handler applies nothing.
                Close();
            }
        }
    }
}
