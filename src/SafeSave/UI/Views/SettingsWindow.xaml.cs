using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Threading;
using Microsoft.Win32;
using SafeSave.Core.Models;
using SafeSave.Engine;
using SafeSave.Resources;
using SafeSave.UI.ViewModels;

namespace SafeSave.UI.Views
{
    /// <summary>
    /// Settings dialog (640x520). Buttons bottom-right; Cancel/Esc-safe
    /// (explicit handlers, no IsDefault/IsCancel triggers - v1.0.9).
    /// Save applies the user layer, refreshes every open document, and
    /// queues the one-off Save As required to change Revit's
    /// numbered-backup count when that value changed.
    ///
    /// v1.0.13: the page content is built in code, section by section,
    /// AFTER the window is shown (see BuildSections). Showing this
    /// window crashed Revit natively during first layout on the pilot
    /// machine (log: crash after "view-model created", before Loaded),
    /// in every XAML-authored variant tried in v1.0.6-v1.0.12, while
    /// the other windows open fine. Building incrementally with a log
    /// line per section isolates any remaining fault to one section.
    /// </summary>
    public partial class SettingsWindow : Window
    {
        private readonly ServiceContext _context;
        private readonly SettingsViewModel _viewModel;

        public SettingsWindow(ServiceContext context)
        {
            _context = context;
            InitializeComponent();
            // Breadcrumbs: opening this window crashed Revit natively on
            // the pilot machine; these lines show how far it gets.
            _context.Logger.Info("SettingsWindow", "Settings XAML loaded.");
            Loaded += delegate
            {
                _context.Logger.Info("SettingsWindow",
                    "Settings window loaded (first layout done); building sections.");
                QueueBuildStep(BuildGeneralSection, "General");
                QueueBuildStep(BuildSnapshotsSection, "Snapshots");
                QueueBuildStep(BuildTeamSyncSection, "Team sync");
                QueueBuildStep(BuildAdvancedSection, "Advanced");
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

        // ------------------------------------------------------------------
        // Incremental section building (v1.0.13)
        // ------------------------------------------------------------------
        private void QueueBuildStep(Action build, string sectionName)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                try
                {
                    _context.Logger.Info("SettingsWindow",
                        "Building section: " + sectionName + ".");
                    build();
                    // v1.0.16: no forced UpdateLayout() - forcing layout inside
                    // a layout-priority callback is needless re-entrancy; the
                    // normal layout pass renders the section.
                    _context.Logger.Info("SettingsWindow",
                        "Section built: " + sectionName + ".");
                }
                catch (Exception ex)
                {
                    _context.Logger.Error("SettingsWindow",
                        "Building section " + sectionName + " failed.", ex);
                }
            }));
        }

        private Style StyleOf(string key)
        {
            return (Style)FindResource(key);
        }

        private static Binding Bind(string path)
        {
            return new Binding(path);
        }

        private static Binding BindPropertyChanged(string path)
        {
            return new Binding(path) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged };
        }

        private TextBlock Header(string text, double marginTop)
        {
            return new TextBlock
            {
                Text = text,
                Style = StyleOf("TitleText"),
                Margin = new Thickness(0, marginTop, 0, 8)
            };
        }

        private TextBlock Label(string text, double marginTop, double marginBottom)
        {
            return new TextBlock
            {
                Text = text,
                Style = StyleOf("FieldLabelText"),
                Margin = new Thickness(0, marginTop, 0, marginBottom)
            };
        }

        private TextBlock Help(string text)
        {
            return new TextBlock
            {
                Text = text,
                Style = StyleOf("HelpText")
            };
        }

        private CheckBox Check(string content, string path, double marginTop)
        {
            CheckBox box = new CheckBox
            {
                Content = content,
                Style = StyleOf("FieldCheckBox"),
                Margin = new Thickness(0, marginTop, 0, 0)
            };
            box.SetBinding(ToggleButton.IsCheckedProperty, Bind(path));
            box.SetBinding(UIElement.IsEnabledProperty, Bind("ControlsEnabled"));
            return box;
        }

        private TextBox BoundTextBox(string path, double? width)
        {
            TextBox box = new TextBox
            {
                Style = StyleOf("FieldTextBox"),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            if (width.HasValue) box.Width = width.Value;
            box.SetBinding(TextBox.TextProperty, BindPropertyChanged(path));
            box.SetBinding(UIElement.IsEnabledProperty, Bind("ControlsEnabled"));
            return box;
        }

        private Grid FolderRow(string path, RoutedEventHandler browseClick)
        {
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBox textBox = new TextBox { Style = StyleOf("FieldTextBox") };
            textBox.SetBinding(TextBox.TextProperty, BindPropertyChanged(path));
            textBox.SetBinding(UIElement.IsEnabledProperty, Bind("ControlsEnabled"));
            Grid.SetColumn(textBox, 0);
            grid.Children.Add(textBox);

            Button browse = new Button
            {
                Content = Strings.Settings_Browse,
                Style = StyleOf("BaseButton"),
                Margin = new Thickness(8, 0, 0, 0)
            };
            browse.Click += browseClick;
            browse.SetBinding(UIElement.IsEnabledProperty, Bind("ControlsEnabled"));
            Grid.SetColumn(browse, 1);
            grid.Children.Add(browse);
            return grid;
        }

        private void BuildGeneralSection()
        {
            SectionsPanel.Children.Add(Header(Strings.Settings_General, 0));
            SectionsPanel.Children.Add(Check(Strings.Settings_AutoSaveEnabled, "AutoSaveEnabled", 0));

            SectionsPanel.Children.Add(Label(Strings.Settings_SaveInterval, 20, 4));
            StackPanel intervalRow = new StackPanel { Orientation = Orientation.Horizontal };
            intervalRow.Children.Add(BoundTextBox("SaveIntervalMinutes", 80));
            intervalRow.Children.Add(new TextBlock
            {
                Text = "min",
                Style = StyleOf("BodyText"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            });
            SectionsPanel.Children.Add(intervalRow);
            SectionsPanel.Children.Add(Help(Strings.Settings_SaveIntervalHelp));

            SectionsPanel.Children.Add(Label(Strings.Settings_IdleWait, 20, 4));
            SectionsPanel.Children.Add(BoundTextBox("IdleWaitSeconds", 140));
            SectionsPanel.Children.Add(Help(Strings.Settings_IdleWaitHelp));

            SectionsPanel.Children.Add(Check(Strings.Settings_ShowCountdown, "ShowCountdown", 20));
            SectionsPanel.Children.Add(Check(Strings.Settings_ShowPanelAtStartup, "ShowStatusPanelAtStartup", 6));
            SectionsPanel.Children.Add(Check(Strings.Settings_FirstRunPrompt, "FirstRunPromptEnabled", 6));
        }

        private void BuildSnapshotsSection()
        {
            SectionsPanel.Children.Add(Header(Strings.Settings_Snapshots, 24));
            SectionsPanel.Children.Add(Check(Strings.Settings_SnapshotsEnabled, "SnapshotsEnabled", 0));

            SectionsPanel.Children.Add(Label(Strings.Settings_SnapshotFolder, 20, 4));
            SectionsPanel.Children.Add(FolderRow("SnapshotFolder", OnBrowseSnapshotFolder));

            TextBlock spaceUsed = new TextBlock { Style = StyleOf("HelpText") };
            spaceUsed.Inlines.Add(new Run(Strings.Settings_SpaceUsed));
            spaceUsed.Inlines.Add(new Run { Text = ": ", FontWeight = FontWeights.SemiBold });
            Run spaceRun = new Run { FontWeight = FontWeights.SemiBold };
            spaceRun.SetBinding(TextBlock.TextProperty, Bind("SpaceUsedText"));
            spaceUsed.Inlines.Add(spaceRun);
            SectionsPanel.Children.Add(spaceUsed);

            SectionsPanel.Children.Add(Label(Strings.Settings_KeepSnapshots, 20, 4));
            SectionsPanel.Children.Add(BoundTextBox("SnapshotsToKeep", 140));

            SectionsPanel.Children.Add(Label(Strings.Settings_SnapshotSizeLimit, 20, 4));
            SectionsPanel.Children.Add(BoundTextBox("SnapshotSizeLimitGB", 140));
        }

        private void BuildTeamSyncSection()
        {
            SectionsPanel.Children.Add(Header(Strings.Settings_TeamSync, 24));
            SectionsPanel.Children.Add(Check(Strings.Settings_SyncEnabled, "SyncEnabled", 0));

            TextBlock help = Help(Strings.Settings_SyncEnabledHelp);
            help.Margin = new Thickness(0, 4, 0, 0);
            SectionsPanel.Children.Add(help);

            SectionsPanel.Children.Add(Label(Strings.Settings_SyncInterval, 20, 4));
            SectionsPanel.Children.Add(BoundTextBox("SyncIntervalMinutes", 140));

            SectionsPanel.Children.Add(Label(Strings.Settings_CommentTemplate, 20, 4));
           SectionsPanel.Children.Add(BoundTextBox("SyncCommentTemplate", null));
            SectionsPanel.Children.Add(Help("Tokens: {user}  {time}  {date}  {datetime}  {project}"));

            SectionsPanel.Children.Add(Label(Strings.Settings_RelinquishLabel, 20, 4));
            ComboBox combo = new ComboBox
            {
                Width = 240,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            combo.Items.Add(new ComboBoxItem { Content = Strings.Settings_RelinquishKeep });
            combo.Items.Add(new ComboBoxItem { Content = Strings.Settings_RelinquishElements });
            combo.Items.Add(new ComboBoxItem { Content = Strings.Settings_RelinquishAll });
            combo.SetBinding(Selector.SelectedIndexProperty, Bind("RelinquishIndex"));
            combo.SetBinding(UIElement.IsEnabledProperty, Bind("ControlsEnabled"));
            SectionsPanel.Children.Add(combo);

            Grid grid = new Grid { Margin = new Thickness(0, 20, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            StackPanel left = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            left.Children.Add(new TextBlock { Text = Strings.Settings_SyncJitter, Style = StyleOf("FieldLabelText") });
            left.Children.Add(BoundTextBox("SyncJitterMaxSeconds", null));
            left.Children.Add(Help(Strings.Settings_SyncJitterHelp));
            Grid.SetColumn(left, 0);
            grid.Children.Add(left);

            StackPanel right = new StackPanel();
            right.Children.Add(new TextBlock { Text = Strings.Settings_SyncRetry, Style = StyleOf("FieldLabelText") });
            right.Children.Add(BoundTextBox("SyncRetryMinutes", null));
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);

            SectionsPanel.Children.Add(grid);
        }

        private void BuildAdvancedSection()
        {
            SectionsPanel.Children.Add(Header(Strings.Settings_Advanced, 24));

            SectionsPanel.Children.Add(new TextBlock
            {
                Text = Strings.Settings_MinFreeDisk,
                Style = StyleOf("FieldLabelText")
            });
            SectionsPanel.Children.Add(BoundTextBox("MinimumFreeDiskMB", 160));

            SectionsPanel.Children.Add(Label(Strings.Settings_LogFolder, 20, 4));
            SectionsPanel.Children.Add(FolderRow("LogFolder", OnBrowseLogFolder));

            SectionsPanel.Children.Add(Label(Strings.Settings_BackupCount, 20, 4));
            SectionsPanel.Children.Add(BoundTextBox("MaximumBackups", 160));
            SectionsPanel.Children.Add(Help(Strings.Settings_BackupCountHelp));

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 24, 0, 0)
            };
            Button export = new Button
            {
                Content = Strings.Settings_Export,
                Style = StyleOf("BaseButton"),
                MinWidth = 110
            };
            export.SetBinding(Button.CommandProperty, Bind("ExportCommand"));
            buttons.Children.Add(export);

            Button import = new Button
            {
                Content = Strings.Settings_Import,
                Style = StyleOf("BaseButton"),
                MinWidth = 110,
                Margin = new Thickness(8, 0, 0, 0)
            };
            import.SetBinding(Button.CommandProperty, Bind("ImportCommand"));
            buttons.Children.Add(import);
            SectionsPanel.Children.Add(buttons);
        }

        // ------------------------------------------------------------------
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
                // v1.0.16: confirm HERE (normal window UI context), never with
                // a modal dialog inside the ExternalEvent handler.
                Autodesk.Revit.UI.TaskDialog dialog = new Autodesk.Revit.UI.TaskDialog(Strings.Error_BackupCountTitle);
                dialog.MainInstruction = string.Format(Strings.Error_BackupCountMessage, effective.MaximumBackups);
                dialog.CommonButtons = Autodesk.Revit.UI.TaskDialogCommonButtons.Yes | Autodesk.Revit.UI.TaskDialogCommonButtons.No;
                dialog.DefaultButton = Autodesk.Revit.UI.TaskDialogResult.No;
                if (dialog.Show() == Autodesk.Revit.UI.TaskDialogResult.Yes)
                {
                    _context.RequestApplyBackupCount(active.Key, effective.MaximumBackups, true);
                }
            }

            // Modeless (v1.0.6): DialogResult cannot be set on a non-modal
            // window; Close() is the equivalent.
            Close();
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
