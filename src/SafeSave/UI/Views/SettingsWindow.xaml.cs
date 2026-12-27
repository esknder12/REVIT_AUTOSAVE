using System;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SafeSave.Core.Models;
using SafeSave.Engine;
using SafeSave.Resources;
using SafeSave.UI.ViewModels;

namespace SafeSave.UI.Views
{
    /// <summary>
    /// Settings dialog (640x520). Buttons bottom-right; Cancel has focus behaviour
    /// via IsCancel (Esc closes without changes). Save applies the user layer,
    /// refreshes every open document, and queues the one-off Save As required to
    /// change Revit's numbered-backup count when that value changed.
    /// </summary>
    public partial class SettingsWindow : Window
    {
        private readonly ServiceContext _context;
        private readonly SettingsViewModel _viewModel;

        public SettingsWindow(ServiceContext context)
        {
            _context = context;
            InitializeComponent();
            // v1.0.7 breadcrumbs: opening this window crashed Revit natively
            // on the pilot machine; these lines show how far it gets.
            _context.Logger.Info("SettingsWindow", "Settings XAML loaded.");
            Loaded += delegate
            {
                _context.Logger.Info("SettingsWindow", "Settings window loaded (first layout done).");
            };
            Closed += delegate
            {
                _context.Logger.Info("SettingsWindow", "Settings window closed.");
            };

            EffectiveSettings initial = context.GetSettingsForActiveOrGlobal();
            _context.Logger.Info("SettingsWindow", "Settings values loaded.");
            _viewModel = new SettingsViewModel(context, initial);
            DataContext = _viewModel;
            _context.Logger.Info("SettingsWindow", "Settings view-model created.");

            _viewModel.ExportRequested += OnExportRequested;
            _viewModel.ImportRequested += OnImportRequested;
        }

        public SettingsViewModel ViewModel
        {
            get { return _viewModel; }
        }

        private void OnSaveClick(object sender, RoutedEventArgs e)
        {
            bool clamped;
            EffectiveSettings effective = _viewModel.BuildEffective(out clamped);
            if (clamped)
            {
                MessageBox.Show(this, Strings.Settings_InvalidValue, Strings.Settings_Title,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            DocumentState active = _context.GetActiveState();
            _context.ApplySettingsDialog(effective, active != null ? active.Document : null);
            _context.Logger.Folder = effective.ResolvedLogFolder;
            _context.AddActivity(ActivityKind.Settings, Strings.Settings_Save);

            if (_viewModel.BackupCountChanged && active != null)
            {
                _context.RequestApplyBackupCount(active.Key, effective.MaximumBackups);
            }

            // Modeless (v1.0.6): DialogResult cannot be set on a non-modal
            // window; Close() is the equivalent.
            Close();
        }

        private void OnTabClick(object sender, RoutedEventArgs e)
        {
            Button button = sender as Button;
            string targetName = button != null ? button.Tag as string : null;

            GeneralPanel.Visibility = Visibility.Collapsed;
            SnapshotsPanel.Visibility = Visibility.Collapsed;
            TeamSyncPanel.Visibility = Visibility.Collapsed;
            AdvancedPanel.Visibility = Visibility.Collapsed;

            ScrollViewer target = FindName(targetName) as ScrollViewer;
            if (target != null)
            {
                target.Visibility = Visibility.Visible;
            }
            _context.Logger.Info("SettingsWindow",
                "Settings tab shown: " + (targetName ?? "?") + ".");
        }

        private void OnCancelClick(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void OnBrowseSnapshotFolder(object sender, RoutedEventArgs e)
        {
            BrowseInto(delegate(string folder) { _viewModel.SnapshotFolder = folder; });
        }

        private void OnBrowseLogFolder(object sender, RoutedEventArgs e)
        {
            BrowseInto(delegate(string folder) { _viewModel.LogFolder = folder; });
        }

        private void BrowseInto(Action<string> apply)
        {
            string folder = FolderBrowser.SelectFolder(Strings.Settings_Browse, null);
            if (!string.IsNullOrWhiteSpace(folder))
            {
                apply(folder);
            }
        }

        private void OnExportRequested(object sender, EventArgs e)
        {
            SaveFileDialog dialog = new SaveFileDialog
            {
                Title = Strings.Settings_ExportDialogTitle,
                Filter = Strings.Settings_FilterJson,
                FileName = "safesave.settings.json",
                DefaultExt = "json",
                AddExtension = true
            };
            if (dialog.ShowDialog(this) == true)
            {
                bool ok = _viewModel.ExportTo(dialog.FileName);
                MessageBox.Show(this,
                    ok ? Strings.Settings_ExportDialogTitle : string.Format(Strings.Error_Generic, string.Empty),
                    Strings.Settings_Title, MessageBoxButton.OK,
                    ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
        }

        private void OnImportRequested(object sender, EventArgs e)
        {
            OpenFileDialog dialog = new OpenFileDialog
            {
                Title = Strings.Settings_ImportDialogTitle,
                Filter = Strings.Settings_FilterJson,
                DefaultExt = "json"
            };
            if (dialog.ShowDialog(this) == true)
            {
                string error;
                bool ok = _viewModel.ImportFrom(dialog.FileName, out error);
                if (!ok)
                {
                    MessageBox.Show(this, string.Format(Strings.Error_Generic, error ?? string.Empty),
                        Strings.Settings_Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }
    }
}
