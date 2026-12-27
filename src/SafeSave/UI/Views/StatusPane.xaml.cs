using System;
using System.Windows.Controls;
using Autodesk.Revit.UI;
using SafeSave.Engine;
using SafeSave.UI.ViewModels;

namespace SafeSave.UI.Views
{
    /// <summary>
    /// Dockable status panel (320px, docks right by default). Implements
    /// IDockablePaneProvider as recommended by the Revit API.
    /// </summary>
    public partial class StatusPane : Page, IDockablePaneProvider
    {
        private readonly ServiceContext _context;
        private readonly StatusViewModel _viewModel;

        public StatusPane(ServiceContext context)
        {
            _context = context;
            InitializeComponent();
            _viewModel = new StatusViewModel(context);
            DataContext = _viewModel;
            _viewModel.OpenRestoreRequested += delegate
            {
                RevitWindowHelper.ShowDialog(new RestoreWindow(_context, _viewModel.CurrentProjectFolderName));
            };
            _viewModel.OpenSettingsRequested += delegate
            {
                RevitWindowHelper.ShowDialog(new SettingsWindow(_context));
            };
        }

        public StatusViewModel ViewModel
        {
            get { return _viewModel; }
        }

        public void SetupDockablePane(DockablePaneProviderData data)
        {
            data.FrameworkElement = this;
            data.InitialState = new DockablePaneState
            {
                DockPosition = DockPosition.Right,
                MinimumWidth = 300
            };
        }
    }
}
