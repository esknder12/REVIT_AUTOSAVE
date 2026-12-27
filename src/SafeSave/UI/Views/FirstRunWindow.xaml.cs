using System;
using System.Windows;
using System.Windows.Input;

namespace SafeSave.UI.Views
{
    /// <summary>
    /// First-run setup (480x360). "Not now" marks the project decided-off;
    /// Esc closes without a decision so the prompt can appear again next time.
    /// </summary>
    public partial class FirstRunWindow : Window
    {
        private static readonly int[] IntervalChoices = { 5, 10, 15, 20, 30, 45, 60 };

        public FirstRunWindow(string projectName, string modelKindLabel, int defaultIntervalMinutes)
        {
            InitializeComponent();
            WasNotNow = false;
            SelectedIntervalMinutes = defaultIntervalMinutes;

            ProjectText.Text = projectName ?? string.Empty;
            ModelText.Text = modelKindLabel ?? string.Empty;

            int selectedIndex = 1; // 10 minutes (spec default)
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

        public bool WasNotNow { get; private set; }

        public int SelectedIntervalMinutes { get; private set; }

        private void OnStartClick(object sender, RoutedEventArgs e)
        {
            int index = IntervalCombo.SelectedIndex;
            if (index >= 0 && index < IntervalChoices.Length)
            {
                SelectedIntervalMinutes = IntervalChoices[index];
            }
            DialogResult = true;
        }

        private void OnNotNowClick(object sender, RoutedEventArgs e)
        {
            WasNotNow = true;
            DialogResult = false;
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                // Close without changes: DialogResult stays null (not "decided").
                Close();
            }
        }
    }
}
