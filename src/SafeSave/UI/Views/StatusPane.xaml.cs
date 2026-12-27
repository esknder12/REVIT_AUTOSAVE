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
            // Never let a window exception escape into the WPF dispatcher
            // (v1.0.5): an unhandled exception there can take Revit down
            // with a fatal error instead of just failing this window.
            _viewModel.OpenRestoreRequested += delegate
            {
                try
                {
                    RevitWindowHelper.ShowModeless(
                        new RestoreWindow(_context, _viewModel.CurrentProjectFolderName),
                        _context.UiApp);
                }
                catch (Exception ex)
                {
                    try { _context.Logger.Error("StatusPane", "Restore window failed.", ex); }
                    catch { }
                }
            };
            _viewModel.OpenSettingsRequested += delegate
            {
                try
                {
                    RevitWindowHelper.ShowModeless(new SettingsWindow(_context), _context.UiApp);
                }
                catch (Exception ex)
                {
                    try { _context.Logger.Error("StatusPane", "Settings window failed.", ex); }
                    catch { }
                }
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
