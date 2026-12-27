using System;
using System.Windows.Input;
using SafeSave.Core.Models;
using SafeSave.Core.Services;
using SafeSave.Engine;
using SafeSave.Resources;

namespace SafeSave.UI.ViewModels
{
    /// <summary>
    /// Settings dialog (640x520, tabs General / Snapshots / Team sync / Advanced).
    /// Editing is disabled when the company file is locked. Export/Import stay
    /// available because they are read/write of the user's own layer only.
    /// </summary>
    public class SettingsViewModel : ViewModelBase
    {
        private readonly ServiceContext _context;
        private readonly EffectiveSettings _initial;

        private bool _autoSaveEnabled;
        private int _saveIntervalMinutes;
        private int _idleWaitSeconds;
        private bool _showCountdown;
        private bool _showStatusPanelAtStartup;
        private bool _firstRunPromptEnabled;

        private bool _snapshotsEnabled;
        private string _snapshotFolder;
        private int _snapshotsToKeep;
        private double _snapshotSizeLimitGB;
        private string _spaceUsedText;

        private bool _syncEnabled;
        private int _syncIntervalMinutes;
        private string _syncCommentTemplate;
        private RelinquishChoice _relinquish;
        private int _syncJitterMaxSeconds;
        private int _syncRetryMinutes;

        private int _minimumFreeDiskMB;
        private string _logFolder;
        private int _maximumBackups;

        public SettingsViewModel(ServiceContext context, EffectiveSettings initial)
        {
            _context = context;
            _initial = initial ?? new EffectiveSettings();
            CompanyLocked = context.Settings.CompanyLocked;

            _autoSaveEnabled = _initial.AutoSaveEnabled;
            _saveIntervalMinutes = _initial.SaveIntervalMinutes;
            _idleWaitSeconds = _initial.IdleWaitSeconds;
            _showCountdown = _initial.ShowCountdown;
            _showStatusPanelAtStartup = _initial.ShowStatusPanelAtStartup;
            _firstRunPromptEnabled = _initial.FirstRunPromptEnabled;

            _snapshotsEnabled = _initial.SnapshotsEnabled;
            _snapshotFolder = _initial.SnapshotFolder ?? string.Empty;
            _snapshotsToKeep = _initial.SnapshotsToKeep;
            _snapshotSizeLimitGB = _initial.SnapshotSizeLimitGB;
            _spaceUsedText = SnapshotNaming.FormatBytes(CurrentSpaceUsedBytes());

            _syncEnabled = _initial.SyncEnabled;
            _syncIntervalMinutes = _initial.SyncIntervalMinutes;
            _syncCommentTemplate = _initial.SyncCommentTemplate ?? CommentTemplate.DefaultTemplate;
            _relinquish = _initial.Relinquish;
            _syncJitterMaxSeconds = _initial.SyncJitterMaxSeconds;
            _syncRetryMinutes = _initial.SyncRetryMinutes;

            _minimumFreeDiskMB = _initial.MinimumFreeDiskMB;
            _logFolder = _initial.LogFolder ?? string.Empty;
            _maximumBackups = _initial.MaximumBackups;

            ExportCommand = new RelayCommand(delegate { Raise(ExportRequested); }, delegate { return true; });
            ImportCommand = new RelayCommand(delegate { Raise(ImportRequested); }, delegate { return true; });
        }

        public ICommand ExportCommand { get; private set; }
        public ICommand ImportCommand { get; private set; }

        public event EventHandler ExportRequested;
        public event EventHandler ImportRequested;

        public bool CompanyLocked { get; private set; }
        public bool ControlsEnabled
        {
            get { return !CompanyLocked; }
        }
        public bool LockedNoteVisible
        {
            get { return CompanyLocked; }
        }

        /// <summary>True when Save should apply a changed numbered-backup count.</summary>
        public bool BackupCountChanged
        {
            get { return _maximumBackups != _initial.MaximumBackups && _maximumBackups > 0; }
        }

        public bool AutoSaveEnabled { get { return _autoSaveEnabled; } set { SetProperty(ref _autoSaveEnabled, value); } }
        public int SaveIntervalMinutes { get { return _saveIntervalMinutes; } set { SetProperty(ref _saveIntervalMinutes, value); } }
        public int IdleWaitSeconds { get { return _idleWaitSeconds; } set { SetProperty(ref _idleWaitSeconds, value); } }
        public bool ShowCountdown { get { return _showCountdown; } set { SetProperty(ref _showCountdown, value); } }
        public bool ShowStatusPanelAtStartup { get { return _showStatusPanelAtStartup; } set { SetProperty(ref _showStatusPanelAtStartup, value); } }
        public bool FirstRunPromptEnabled { get { return _firstRunPromptEnabled; } set { SetProperty(ref _firstRunPromptEnabled, value); } }

        public bool SnapshotsEnabled { get { return _snapshotsEnabled; } set { SetProperty(ref _snapshotsEnabled, value); } }
        public string SnapshotFolder { get { return _snapshotFolder; } set { SetProperty(ref _snapshotFolder, value); RefreshSpaceUsed(); } }
        public int SnapshotsToKeep { get { return _snapshotsToKeep; } set { SetProperty(ref _snapshotsToKeep, value); } }
        public double SnapshotSizeLimitGB { get { return _snapshotSizeLimitGB; } set { SetProperty(ref _snapshotSizeLimitGB, value); } }
        public string SpaceUsedText { get { return _spaceUsedText; } private set { SetProperty(ref _spaceUsedText, value); } }

        public bool SyncEnabled { get { return _syncEnabled; } set { SetProperty(ref _syncEnabled, value); } }
        public int SyncIntervalMinutes { get { return _syncIntervalMinutes; } set { SetProperty(ref _syncIntervalMinutes, value); } }
        public string SyncCommentTemplate { get { return _syncCommentTemplate; } set { SetProperty(ref _syncCommentTemplate, value); } }
        public RelinquishChoice RelinquishChoiceValue { get { return _relinquish; } set { if (SetProperty(ref _relinquish, value)) { OnPropertyChanged("RelinquishKeep"); OnPropertyChanged("RelinquishElements"); OnPropertyChanged("RelinquishAll"); } } }
        public bool RelinquishKeep { get { return _relinquish == RelinquishChoice.KeepEverything; } set { if (value) RelinquishChoiceValue = RelinquishChoice.KeepEverything; } }
        public bool RelinquishElements { get { return _relinquish == RelinquishChoice.RelinquishElementsOnly; } set { if (value) RelinquishChoiceValue = RelinquishChoice.RelinquishElementsOnly; } }
        public bool RelinquishAll { get { return _relinquish == RelinquishChoice.RelinquishEverything; } set { if (value) RelinquishChoiceValue = RelinquishChoice.RelinquishEverything; } }

        /// <summary>ComboBox index for the relinquish choice (v1.0.12 rebuild:
        /// 0 = keep everything, 1 = relinquish elements, 2 = relinquish all).</summary>
        public int RelinquishIndex
        {
            get
            {
                if (_relinquish == RelinquishChoice.RelinquishElementsOnly) return 1;
                if (_relinquish == RelinquishChoice.RelinquishEverything) return 2;
                return 0;
            }
            set
            {
                RelinquishChoiceValue = value == 1
                    ? RelinquishChoice.RelinquishElementsOnly
                    : value == 2 ? RelinquishChoice.RelinquishEverything : RelinquishChoice.KeepEverything;
            }
        }
        public int SyncJitterMaxSeconds { get { return _syncJitterMaxSeconds; } set { SetProperty(ref _syncJitterMaxSeconds, value); } }
        public int SyncRetryMinutes { get { return _syncRetryMinutes; } set { SetProperty(ref _syncRetryMinutes, value); } }

        public int MinimumFreeDiskMB { get { return _minimumFreeDiskMB; } set { SetProperty(ref _minimumFreeDiskMB, value); } }
        public string LogFolder { get { return _logFolder; } set { SetProperty(ref _logFolder, value); } }
        public int MaximumBackups { get { return _maximumBackups; } set { SetProperty(ref _maximumBackups, value); OnPropertyChanged("BackupCountChanged"); } }

        public EffectiveSettings BuildEffective(out bool clamped)
        {
            EffectiveSettings result = new EffectiveSettings
            {
                AutoSaveEnabled = _autoSaveEnabled,
                SaveIntervalMinutes = _saveIntervalMinutes,
                IdleWaitSeconds = _idleWaitSeconds,
                ShowCountdown = _showCountdown,
                ShowStatusPanelAtStartup = _showStatusPanelAtStartup,
                FirstRunPromptEnabled = _firstRunPromptEnabled,
                SnapshotsEnabled = _snapshotsEnabled,
                SnapshotFolder = (_snapshotFolder ?? string.Empty).Trim(),
                SnapshotsToKeep = _snapshotsToKeep,
                SnapshotSizeLimitGB = _snapshotSizeLimitGB,
                SyncEnabled = _syncEnabled,
                SyncIntervalMinutes = _syncIntervalMinutes,
                SyncCommentTemplate = (_syncCommentTemplate ?? string.Empty).Trim(),
                Relinquish = _relinquish,
                SyncJitterMaxSeconds = _syncJitterMaxSeconds,
                SyncRetryMinutes = _syncRetryMinutes,
                MinimumFreeDiskMB = _minimumFreeDiskMB,
                LogFolder = (_logFolder ?? string.Empty).Trim(),
                MaximumBackups = _maximumBackups
            };
            int beforeInterval = result.SaveIntervalMinutes;
            int beforeKeep = result.SnapshotsToKeep;
            int beforeSync = result.SyncIntervalMinutes;
            result.Clamp();
            clamped = result.SaveIntervalMinutes != beforeInterval ||
                      result.SnapshotsToKeep != beforeKeep ||
                      result.SyncIntervalMinutes != beforeSync;
            return result;
        }

        public bool ExportTo(string path)
        {
            try
            {
                _context.Settings.ExportUserSettings(path);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public bool ImportFrom(string path, out string error)
        {
            bool ok = _context.Settings.ImportUserSettings(path, out error);
            if (ok)
            {
                _context.RefreshAllDocumentSettings();
            }
            return ok;
        }

        private long CurrentSpaceUsedBytes()
        {
            return SpaceUsedBytesFor(CurrentSnapshotRoot());
        }

        private long SpaceUsedBytesFor(string folder)
        {
            try
            {
                DocumentState state = _context.GetActiveState();
                string fileName = state != null ? System.IO.Path.GetFileName(state.PathName ?? string.Empty) : null;
                if (!string.IsNullOrWhiteSpace(fileName))
                {
                    return _context.Snapshots.GetProjectSnapshotBytes(folder, fileName);
                }
            }
            catch { }
            return _context.Snapshots.GetSpaceUsedBytes(folder);
        }

        /// <summary>Snapshot folder for the active project (beside its file by
        /// default, custom folder when set) - v1.0.9/v1.0.12 flat layout.</summary>
        private string CurrentSnapshotRoot()
        {
            try
            {
                DocumentState state = _context.GetActiveState();
                if (state != null && !string.IsNullOrWhiteSpace(state.PathName))
                {
                    return _context.Snapshots.GetSnapshotRoot(state.PathName, _initial);
                }
            }
            catch { }
            return _initial.ResolvedSnapshotFolder;
        }

        private void RefreshSpaceUsed()
        {
            try
            {
                string folder = string.IsNullOrWhiteSpace(_snapshotFolder)
                    ? CurrentSnapshotRoot()
                    : _snapshotFolder.Trim();
                SpaceUsedText = SnapshotNaming.FormatBytes(SpaceUsedBytesFor(folder));
            }
            catch
            {
                SpaceUsedText = "—";
            }
        }

        private void Raise(EventHandler handler)
        {
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        public static string InvalidValueMessage
        {
            get { return Strings.Settings_InvalidValue; }
        }
    }
}
