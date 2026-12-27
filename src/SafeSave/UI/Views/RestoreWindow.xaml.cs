using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using SafeSave.Core.Services;
using SafeSave.Engine;
using SafeSave.Resources;
using SafeSave.UI.ViewModels;

namespace SafeSave.UI.Views
{
    /// <summary>
    /// Restore window. "Open copy" stages the snapshot into a fresh temp folder
    /// and opens that copy, so the original project file (and the snapshot
    /// itself) can never be overwritten by restoring.
    /// </summary>
    public partial class RestoreWindow : Window
    {
        private readonly ServiceContext _context;
        private readonly RestoreViewModel _viewModel;

        public RestoreWindow(ServiceContext context, string initialProjectFolder)
        {
            _context = context;
            InitializeComponent();
            _viewModel = new RestoreViewModel(context, initialProjectFolder);
            DataContext = _viewModel;
        }

        private void OnShowInFolderClick(object sender, RoutedEventArgs e)
        {
            string path = SelectedPath();
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            catch
            {
            }
        }

        private void OnOpenCopyClick(object sender, RoutedEventArgs e)
        {
            string path = SelectedPath();
            if (string.IsNullOrWhiteSpace(path)) return;

            try
            {
                string folder = Path.Combine(
                    Path.GetTempPath(), "SafeSave", "Restore",
                    SnapshotNaming.SanitizeProjectName(Path.GetFileName(path)) + "-" +
                    DateTime.Now.ToString("yyyyMMddHHmmss"));
                Directory.CreateDirectory(folder);
                string copyPath = Path.Combine(folder, Path.GetFileName(path));
                File.Copy(path, copyPath, false);

                Close(); // close first so Revit can activate the copy (modeless, v1.0.6)
                _context.OpenDocumentCopy(copyPath);
                _context.AddActivity(Core.Models.ActivityKind.Info,
                    string.Format(Strings.Activity_SavedManual, Path.GetFileName(copyPath), DateTime.Now.ToString("HH:mm")));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, string.Format(Strings.Restore_OpenFailed, ex.Message),
                    Strings.Restore_Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void OnCancelClick(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private string SelectedPath()
        {
            SnapshotRowViewModel row = _viewModel.SelectedSnapshot;
            return row != null ? row.FullPath : null;
        }
    }
}
