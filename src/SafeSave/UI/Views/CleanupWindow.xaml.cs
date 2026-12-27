using System.IO;
using System.Windows;
using SafeSave.Engine;
using SafeSave.Resources;
using SafeSave.UI.ViewModels;

namespace SafeSave.UI.Views
{
    /// <summary>
    /// Clean backups (720x520). Nothing moves without the preview being shown
    /// first. Cancel carries the focus (destructive-action safety); where no
    /// Recycle Bin exists (network share) the user is warned and asked again
    /// before anything is deleted permanently.
    /// </summary>
    public partial class CleanupWindow : Window
    {
        private readonly CleanupViewModel _viewModel;

        public CleanupWindow(ServiceContext context, string initialFolder)
        {
            InitializeComponent();
            _viewModel = new CleanupViewModel(context, initialFolder);
            DataContext = _viewModel;
            Loaded += delegate
            {
                CancelButton.Focus();
                _viewModel.ScanAsync();
            };
        }

        private void OnCancelClick(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void OnBrowseClick(object sender, RoutedEventArgs e)
        {
            string folder = FolderBrowser.SelectFolder(Strings.Cleanup_FolderLabel, _viewModel.Folder);
            if (!string.IsNullOrWhiteSpace(folder))
            {
                _viewModel.Folder = folder;
            }
        }

        private void OnMoveClick(object sender, RoutedEventArgs e)
        {
            if (_viewModel.SelectedRows.Count == 0)
            {
                return;
            }

            string firstPath = _viewModel.SelectedRows[0].FullPath;
            bool canRecycle = RecycleBinService.CanUseRecycleBin(firstPath);
            bool permanent = false;

            if (!canRecycle)
            {
                MessageBoxResult answer = MessageBox.Show(this, Strings.Cleanup_NetworkMessage,
                    Strings.Cleanup_NetworkTitle, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes)
                {
                    return;
                }
                permanent = true;
            }

            string message = _viewModel.MoveSelected(permanent);
            MessageBox.Show(this, message, Strings.Cleanup_Title, MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
