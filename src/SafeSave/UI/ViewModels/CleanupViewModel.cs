using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using SafeSave.Core.Services;
using SafeSave.Engine;
using SafeSave.Resources;

namespace SafeSave.UI.ViewModels
{
    public class CleanupRowViewModel : ViewModelBase
    {
        private bool _isSelected;
        private readonly Action _onSelectionChanged;

        public CleanupRowViewModel(BackupCandidate candidate, bool initiallySelected, Action onSelectionChanged)
        {
            Candidate = candidate;
            _isSelected = initiallySelected;
            _onSelectionChanged = onSelectionChanged;
        }

        public BackupCandidate Candidate { get; private set; }

        public string FileName { get { return Candidate.FileName; } }
        public string DateText { get { return Candidate.LastWriteTime.ToString("yyyy-MM-dd HH:mm"); } }
        public string SizeText { get { return Candidate.SizeDisplay; } }
        public string FullPath { get { return Candidate.FullPath; } }

        public bool IsSelected
        {
            get { return _isSelected; }
            set
            {
                if (SetProperty(ref _isSelected, value) && _onSelectionChanged != null)
                {
                    _onSelectionChanged();
                }
            }
        }
    }

    /// <summary>
    /// Clean backups (720x520): folder picker, subfolders option, Scan, preview
    /// table with checkboxes, footer totals. The newest backup of each file is
    /// never listed (always kept). Cancel is the focused button in the window.
    /// </summary>
    public class CleanupViewModel : ViewModelBase
    {
        private readonly ServiceContext _context;
        private string _folder;
        private bool _includeSubfolders;
        private bool _isScanning;
        private string _summaryText;
        private bool _hasResults;

        public CleanupViewModel(ServiceContext context, string initialFolder)
        {
            _context = context;
            _folder = initialFolder ?? string.Empty;
            Rows = new ObservableCollection<CleanupRowViewModel>();
            _summaryText = string.Format(Strings.Cleanup_SelectedSummary, 0, 0);
            ScanCommand = new RelayCommand(delegate { ScanAsync(); }, delegate { return !IsScanning; });
            MoveCommand = new RelayCommand(delegate { /* executed by the window after confirmation */ });
        }

        public ObservableCollection<CleanupRowViewModel> Rows { get; private set; }

        public ICommand ScanCommand { get; private set; }
        public ICommand MoveCommand { get; private set; }

        public string Folder
        {
            get { return _folder; }
            set { SetProperty(ref _folder, value); }
        }

        public bool IncludeSubfolders
        {
            get { return _includeSubfolders; }
            set { SetProperty(ref _includeSubfolders, value); }
        }

        public bool IsScanning
        {
            get { return _isScanning; }
            private set
            {
                if (SetProperty(ref _isScanning, value))
                {
                    OnPropertyChanged("EmptyText");
                }
            }
        }

        public string SummaryText
        {
            get { return _summaryText; }
            private set { SetProperty(ref _summaryText, value); }
        }

        public bool HasResults
        {
            get { return _hasResults; }
            private set
            {
                if (SetProperty(ref _hasResults, value))
                {
                    OnPropertyChanged("HasNoResults");
                }
            }
        }

        public bool HasNoResults
        {
            get { return !_hasResults; }
        }

        public string EmptyText
        {
            get { return IsScanning ? Strings.Cleanup_Scanning : Strings.Cleanup_Empty; }
        }

        public List<CleanupRowViewModel> SelectedRows
        {
            get { return Rows.Where(r => r.IsSelected).ToList(); }
        }

        public long SelectedBytes
        {
            get { return SelectedRows.Sum(r => Math.Max(0, r.Candidate.SizeBytes)); }
        }

        public async void ScanAsync()
        {
            if (IsScanning || string.IsNullOrWhiteSpace(Folder)) return;
            IsScanning = true;
            Rows.Clear();
            HasResults = false;
            UpdateSummary();
            try
            {
                string root = Folder.Trim();
                bool recursive = IncludeSubfolders;
                List<string> centrals = _context.GetCentralPathsOfOpenDocuments();
                List<BackupCandidate> candidates = await Task.Run(
                    delegate { return _context.Cleanup.Scan(root, recursive, centrals); }).ConfigureAwait(true);

                CleanupPlan plan = CleanupPlanner.Plan(candidates);
                foreach (BackupCandidate candidate in plan.Recommended)
                {
                    Rows.Add(new CleanupRowViewModel(candidate, true, UpdateSummary));
                }
                HasResults = Rows.Count > 0;
            }
            catch (Exception ex)
            {
                _context.Logger.Warn("Cleanup", "Scan failed: " + ex.Message);
            }
            finally
            {
                IsScanning = false;
                UpdateSummary();
            }
        }

        public string MoveSelected(bool permanent)
        {
            List<CleanupRowViewModel> selected = SelectedRows;
            int moved = 0;
            long bytes = 0;
            List<CleanupRowViewModel> done = new List<CleanupRowViewModel>();
            foreach (CleanupRowViewModel row in selected)
            {
                bool ok = permanent
                    ? RecycleBinService.DeletePermanently(row.FullPath)
                    : RecycleBinService.MoveToRecycleBin(row.FullPath);
                if (ok)
                {
                    moved++;
                    bytes += Math.Max(0, row.Candidate.SizeBytes);
                    done.Add(row);
                }
            }
            foreach (CleanupRowViewModel row in done)
            {
                Rows.Remove(row);
            }
            HasResults = Rows.Count > 0;
            UpdateSummary();
            string message = permanent
                ? string.Format(Strings.Cleanup_Deleted, moved, SnapshotNaming.FormatBytes(bytes))
                : string.Format(Strings.Cleanup_Moved, moved, SnapshotNaming.FormatBytes(bytes));
            if (moved > 0)
            {
                _context.AddActivity(Core.Models.ActivityKind.Cleanup, message);
                _context.Logger.Info("CleanupService", message);
            }
            return message;
        }

        private void UpdateSummary()
        {
            int selected = Rows.Count(r => r.IsSelected);
            SummaryText = string.Format(Strings.Cleanup_SelectedSummary, Rows.Count, selected);
        }
    }
}
