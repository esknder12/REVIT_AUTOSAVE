using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SafeSave.Core.Models;
using SafeSave.Core.Services;
using SafeSave.Engine;
using SafeSave.Resources;

namespace SafeSave.UI.ViewModels
{
    public class ActivityItemViewModel
    {
        public string TimeText { get; set; }
        public string Message { get; set; }
        public string Glyph { get; set; }
        public Brush AccentBrush { get; set; }
    }

    /// <summary>
    /// Status panel view model. Status is always icon + text (never colour alone).
    /// All refreshes arrive from arbitrary threads (scheduler, snapshot copies),
    /// so they are marshalled to the WPF dispatcher here.
    /// </summary>
    public class StatusViewModel : ViewModelBase, IDisposable
    {
        private static readonly Brush SuccessBrush = Freeze("#1E7F4F");
        private static readonly Brush WarningBrush = Freeze("#8A5A00");
        private static readonly Brush DangerBrush = Freeze("#B3261E");
        private static readonly Brush PrimaryBrush = Freeze("#1D5FD1");
        private static readonly Brush GreyBrush = Freeze("#55606E");

        private static readonly Brush SuccessTint = Freeze("#E6F4EC");
        private static readonly Brush WarningTint = Freeze("#FBF0D9");
        private static readonly Brush DangerTint = Freeze("#FDECEA");
        private static readonly Brush PrimaryTint = Freeze("#E8F0FE");
        private static readonly Brush GreyTint = Freeze("#EEF0F3");

        private readonly ServiceContext _context;
        private int _refreshPending;

        private string _projectTitle;
        private string _modelKindLabel;
        private string _stateHeadline;
        private string _stateDetail;
        private string _stateGlyph;
        private Brush _stateBrush;
        private Brush _stateTintBrush;
        private string _lastSaveText;
        private string _lastSnapshotText;
        private string _lastSyncText;
        private string _nextSyncText;
        private bool _showSyncRows;
        private bool _showSyncButton;
        private bool _hasDocument;
        private bool _hasActivity;

        public StatusViewModel(ServiceContext context)
        {
            _context = context;
            ActivityItems = new ObservableCollection<ActivityItemViewModel>();

            SaveNowCommand = new RelayCommand(OnSaveNow, delegate { return _hasDocument; });
            SyncNowCommand = new RelayCommand(OnSyncNow, delegate { return _hasDocument && _showSyncRows; });
            RestoreCommand = new RelayCommand(delegate { Raise(OpenRestoreRequested); });
            OpenSettingsCommand = new RelayCommand(delegate { Raise(OpenSettingsRequested); });

            _context.StatusChanged += OnContextChanged;
            _context.ActivityChanged += OnContextChanged;
            _context.Scheduler.Ticked += OnContextChanged;

            RefreshNow();
        }

        public ObservableCollection<ActivityItemViewModel> ActivityItems { get; private set; }

        public ICommand SaveNowCommand { get; private set; }
        public ICommand SyncNowCommand { get; private set; }
        public ICommand RestoreCommand { get; private set; }
        public ICommand OpenSettingsCommand { get; private set; }

        public event EventHandler OpenRestoreRequested;
        public event EventHandler OpenSettingsRequested;

        /// <summary>Sanitised project folder name, used to pre-select Restore.</summary>
        public string CurrentProjectFolderName { get; private set; }

        public string ProjectTitle { get { return _projectTitle; } private set { SetProperty(ref _projectTitle, value); } }
        public string ModelKindLabel { get { return _modelKindLabel; } private set { SetProperty(ref _modelKindLabel, value); } }
        public string StateHeadline { get { return _stateHeadline; } private set { SetProperty(ref _stateHeadline, value); } }
        public string StateDetail { get { return _stateDetail; } private set { SetProperty(ref _stateDetail, value); } }
        public string StateGlyph { get { return _stateGlyph; } private set { SetProperty(ref _stateGlyph, value); } }
        public Brush StateBrush { get { return _stateBrush; } private set { SetProperty(ref _stateBrush, value); } }
        public Brush StateTintBrush { get { return _stateTintBrush; } private set { SetProperty(ref _stateTintBrush, value); } }
        public string LastSaveText { get { return _lastSaveText; } private set { SetProperty(ref _lastSaveText, value); } }
        public string LastSnapshotText { get { return _lastSnapshotText; } private set { SetProperty(ref _lastSnapshotText, value); } }
        public string LastSyncText { get { return _lastSyncText; } private set { SetProperty(ref _lastSyncText, value); } }
        public string NextSyncText { get { return _nextSyncText; } private set { SetProperty(ref _nextSyncText, value); } }
        public bool ShowSyncRows { get { return _showSyncRows; } private set { SetProperty(ref _showSyncRows, value); } }
        public bool ShowSyncButton { get { return _showSyncButton; } private set { SetProperty(ref _showSyncButton, value); } }
        public bool HasDocument { get { return _hasDocument; } private set { SetProperty(ref _hasDocument, value); } }
        public bool HasNoActivity { get { return !_hasActivity; } }

        public void Dispose()
        {
            _context.StatusChanged -= OnContextChanged;
            _context.ActivityChanged -= OnContextChanged;
            _context.Scheduler.Ticked -= OnContextChanged;
        }

        private void OnSaveNow(object parameter)
        {
            DocumentState state = _context.GetActiveState();
            if (state == null) return;
            _context.RequestSave(state.Key, SaveRequestKind.ManualSave, true);
        }

        private void OnSyncNow(object parameter)
        {
            DocumentState state = _context.GetActiveState();
            if (state == null) return;
            _context.RequestSave(state.Key, SaveRequestKind.SyncOnly, true);
        }

        private void Raise(EventHandler handler)
        {
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        private void OnContextChanged()
        {
            MarshalRefresh();
        }

        private void MarshalRefresh()
        {
            try
            {
                var app = Application.Current;
                if (app == null)
                {
                    RefreshNow();
                    return;
                }
                // Coalesce: at most one queued refresh. The scheduler ticks
                // every second; without this, refreshes pile up in the
                // dispatcher queue while Revit is busy (modal command,
                // saving) and then flood the UI thread afterwards (v1.0.16).
                if (System.Threading.Interlocked.Exchange(ref _refreshPending, 1) == 1)
                {
                    return;
                }
                app.Dispatcher.BeginInvoke(new Action(delegate
                {
                    System.Threading.Interlocked.Exchange(ref _refreshPending, 0);
                    RefreshNow();
                }));
            }
            catch
            {
                System.Threading.Interlocked.Exchange(ref _refreshPending, 0);
                // Dispatcher gone (Revit closing): nothing to refresh.
            }
        }

        public void RefreshNow()
        {
            try
            {
                StatusSnapshot snapshot = _context.GetActiveStatusSnapshot();
                if (snapshot == null)
                {
                    HasDocument = false;
                    ProjectTitle = Strings.Model_None;
                    ModelKindLabel = Strings.Pane_NoProject;
                    StateHeadline = Strings.State_Off;
                    StateDetail = Strings.Pane_NoProject;
                    StateGlyph = "○";
                    StateBrush = GreyBrush;
                    StateTintBrush = GreyTint;
                    LastSaveText = Strings.Common_Never;
                    LastSnapshotText = Strings.Common_Never;
                    LastSyncText = Strings.Common_Never;
                    NextSyncText = string.Empty;
                    ShowSyncRows = false;
                    ShowSyncButton = false;
                    CurrentProjectFolderName = null;
                }
                else
                {
                    HasDocument = true;
                    ProjectTitle = string.IsNullOrWhiteSpace(snapshot.Title)
                        ? System.IO.Path.GetFileName(snapshot.PathName ?? string.Empty)
                        : snapshot.Title;
                    ModelKindLabel = ServiceContext.DescribeModelKind(snapshot.Kind);

                    bool isCentralOrCloudSync =
                        snapshot.Kind == ModelKind.CentralLocalCopy ||
                        snapshot.Kind == ModelKind.CloudWorkshared;
                    ShowSyncRows = isCentralOrCloudSync;
                    ShowSyncButton = isCentralOrCloudCopy(snapshot.Kind);
                    CurrentProjectFolderName = string.IsNullOrWhiteSpace(snapshot.PathName)
                        ? SnapshotNaming.SanitizeProjectName(ProjectTitle)
                        : SnapshotNaming.SanitizeProjectName(snapshot.PathName);

                    ApplyStateText(snapshot);
                    LastSaveText = FormatTime(snapshot.LastSaveTime);
                    LastSnapshotText = FormatTime(snapshot.LastSnapshotTime);
                    LastSyncText = FormatTime(snapshot.LastSyncTime);
                    NextSyncText = snapshot.SyncCountdown.HasValue
                        ? string.Format(Strings.State_NextSyncIn, FormatCountdown(snapshot.SyncCountdown.Value))
                        : string.Empty;
                }

                RefreshActivity();
                CommandManager.InvalidateRequerySuggested();
            }
            catch
            {
                // The panel must never break Revit.
            }
        }

        private static bool isCentralOrCloudCopy(ModelKind kind)
        {
            return kind == ModelKind.CentralLocalCopy || kind == ModelKind.CloudWorkshared;
        }

        private void ApplyStateText(StatusSnapshot snapshot)
        {
            switch (snapshot.State)
            {
                case ProtectionState.Saving:
                    StateHeadline = Strings.State_Saving;
                    StateDetail = string.Format(Strings.State_SavingDetail, ProjectTitle);
                    StateGlyph = "↻";
                    StateBrush = PrimaryBrush;
                    StateTintBrush = PrimaryTint;
                    break;
                case ProtectionState.Syncing:
                    StateHeadline = Strings.State_Syncing;
                    StateDetail = string.Format(Strings.State_SyncingDetail, ProjectTitle);
                    StateGlyph = "↻";
                    StateBrush = PrimaryBrush;
                    StateTintBrush = PrimaryTint;
                    break;
                case ProtectionState.Waiting:
                    StateHeadline = Strings.State_Waiting;
                    StateDetail = string.IsNullOrWhiteSpace(snapshot.GateMessage)
                        ? Strings.State_WaitingDetail
                        : snapshot.GateMessage;
                    StateGlyph = "…";
                    StateBrush = WarningBrush;
                    StateTintBrush = WarningTint;
                    break;
                case ProtectionState.NeedsFirstSave:
                    StateHeadline = Strings.State_NeedsFirstSave;
                    StateDetail = Strings.State_NeedsFirstSaveDetail;
                    StateGlyph = "!";
                    StateBrush = WarningBrush;
                    StateTintBrush = WarningTint;
                    break;
                case ProtectionState.SyncFailed:
                    StateHeadline = Strings.State_SyncFailed;
                    StateDetail = string.IsNullOrWhiteSpace(snapshot.LastError)
                        ? Strings.State_SyncFailed
                        : snapshot.LastError;
                    StateGlyph = "!";
                    StateBrush = DangerBrush;
                    StateTintBrush = DangerTint;
                    break;
                case ProtectionState.SaveFailed:
                    StateHeadline = Strings.State_SaveFailed;
                    StateDetail = Strings.State_SaveFailedDetail;
                    StateGlyph = "✕";
                    StateBrush = DangerBrush;
                    StateTintBrush = DangerTint;
                    break;
                case ProtectionState.Off:
                    StateHeadline = Strings.State_Off;
                    StateDetail = Strings.State_OffDetail;
                    StateGlyph = "○";
                    StateBrush = GreyBrush;
                    StateTintBrush = GreyTint;
                    break;
                default: // Protected
                    StateHeadline = Strings.State_Protected;
                    if (snapshot.ShowCountdown && snapshot.SaveCountdown.HasValue)
                    {
                        StateDetail = string.Format(Strings.State_NextSaveIn, FormatCountdown(snapshot.SaveCountdown.Value));
                    }
                    else
                    {
                        StateDetail = Strings.State_AllSaved;
                    }
                    StateGlyph = "✓";
                    StateBrush = SuccessBrush;
                    StateTintBrush = SuccessTint;
                    break;
            }
        }

        private void RefreshActivity()
        {
            List<ActivityEntry> entries = _context.ActivitySnapshot();
            ActivityItems.Clear();
            int take = Math.Min(entries.Count, 8);
            for (int i = 0; i < take; i++)
            {
                ActivityEntry e = entries[i];
                ActivityItems.Add(new ActivityItemViewModel
                {
                    TimeText = e.TimeDisplay,
                    Message = e.Message,
                    Glyph = GlyphFor(e.Kind),
                    AccentBrush = BrushFor(e.Kind)
                });
            }
            bool has = entries.Count > 0;
            if (has != _hasActivity)
            {
                _hasActivity = has;
                OnPropertyChanged("HasNoActivity");
            }
        }

        private static string FormatTime(DateTime? time)
        {
            return time.HasValue ? time.Value.ToString("HH:mm") : Strings.Common_Never;
        }

        public static string FormatCountdown(TimeSpan span)
        {
            if (span < TimeSpan.Zero) span = TimeSpan.Zero;
            if (span.TotalHours >= 1)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}",
                    (int)span.TotalHours, span.Minutes, span.Seconds);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}",
                (int)span.TotalMinutes, span.Seconds);
        }

        private static string GlyphFor(ActivityKind kind)
        {
            switch (kind)
            {
                case ActivityKind.Saved:
                case ActivityKind.Sync:
                    return "✓";
                case ActivityKind.Snapshot:
                    return "✓";
                case ActivityKind.Skipped:
                case ActivityKind.Waiting:
                    return "…";
                case ActivityKind.SyncFailed:
                case ActivityKind.Error:
                    return "!";
                case ActivityKind.Cleanup:
                    return "✓";
                default:
                    return "•";
            }
        }

        private static Brush BrushFor(ActivityKind kind)
        {
            switch (kind)
            {
                case ActivityKind.SyncFailed:
                case ActivityKind.Error:
                    return DangerBrush;
                case ActivityKind.Skipped:
                case ActivityKind.Waiting:
                    return WarningBrush;
                case ActivityKind.Saved:
                case ActivityKind.Sync:
                case ActivityKind.Snapshot:
                case ActivityKind.Cleanup:
                    return SuccessBrush;
                default:
                    return GreyBrush;
            }
        }

        private static Brush Freeze(string hex)
        {
            Brush brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }
    }
}
