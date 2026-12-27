using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SafeSave.Core.Models;
using SafeSave.Core.Services;
using SafeSave.Engine;
using SafeSave.Resources;

namespace SafeSave.UI.ViewModels
{
    public class SnapshotRowViewModel
    {
        public SnapshotInfo Info { get; set; }
        public string DateText { get { return Info != null ? Info.DateDisplay : string.Empty; } }
        public string SizeText { get { return Info != null ? Info.SizeDisplay : string.Empty; } }
        public string TypeText
        {
            get
            {
                if (Info == null) return string.Empty;
                switch (Info.Kind)
                {
                    case SnapshotKind.ManualSave: return Strings.Restore_TypeManual;
                    case SnapshotKind.Sync: return Strings.Restore_TypeSync;
                    default: return Strings.Restore_TypeAuto;
                }
            }
        }
        public string FullPath { get { return Info != null ? Info.FullPath : string.Empty; } }
    }

    /// <summary>Restore window (720x480): project dropdown + Date / Size / Type table.</summary>
    public class RestoreViewModel : ViewModelBase
    {
        private readonly ServiceContext _context;
        private Dictionary<string, string> _foldersByProject;
        private string _snapshotRoot;
        private string _selectedProject;
        private SnapshotRowViewModel _selectedSnapshot;
        private bool _hasSnapshots;

        public RestoreViewModel(ServiceContext context, string initialProjectFolder)
        {
            _context = context;
            Projects = new ObservableCollection<string>();
            Rows = new ObservableCollection<SnapshotRowViewModel>();
            RefreshProjects(initialProjectFolder);
        }

        public ObservableCollection<string> Projects { get; private set; }
        public ObservableCollection<SnapshotRowViewModel> Rows { get; private set; }

        public string SelectedProject
        {
            get { return _selectedProject; }
            set
            {
                if (SetProperty(ref _selectedProject, value))
                {
                    LoadRows();
                }
            }
        }

        public SnapshotRowViewModel SelectedSnapshot
        {
            get { return _selectedSnapshot; }
            set { SetProperty(ref _selectedSnapshot, value); }
        }

        public bool HasSnapshots
        {
            get { return _hasSnapshots; }
            private set { SetProperty(ref _hasSnapshots, value); }
        }

        public bool HasNoSnapshots
        {
            get { return !_hasSnapshots; }
            private set { OnPropertyChanged("HasNoSnapshots"); }
        }

        public string SnapshotRoot
        {
            get { return _snapshotRoot; }
        }

        private void RefreshProjects(string initialProjectFolder)
        {
            // Legacy/display root (custom shared folder or LocalAppData default).
            _snapshotRoot = _context.GetSettingsForActiveOrGlobal().ResolvedSnapshotFolder;
            // v1.0.9: actual per-project folders (beside each project file by
            // default, or under the custom shared root when one is set).
            _foldersByProject = _context.GetSnapshotFoldersByProject();
            Projects.Clear();
            foreach (string name in _foldersByProject.Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
            {
                Projects.Add(name);
            }
            if (!string.IsNullOrWhiteSpace(initialProjectFolder) && !Projects.Contains(initialProjectFolder))
            {
                // Still selectable so LoadRows can show the empty state for it.
                Projects.Insert(0, initialProjectFolder);
            }
            if (Projects.Count > 0)
            {
                SelectedProject = !string.IsNullOrWhiteSpace(initialProjectFolder) && Projects.Contains(initialProjectFolder)
                    ? initialProjectFolder
                    : Projects[0];
            }
            else
            {
                LoadRows();
            }
        }

        private void LoadRows()
        {
            Rows.Clear();
            SelectedSnapshot = null;
            if (string.IsNullOrWhiteSpace(_selectedProject))
            {
                HasSnapshots = false;
                return;
            }
            string folder;
            if (_foldersByProject == null ||
                !_foldersByProject.TryGetValue(_selectedProject, out folder))
            {
                folder = System.IO.Path.Combine(_snapshotRoot, _selectedProject);
            }
            // Flat layout (v1.0.12): folder may hold several projects -
            // filter to the selected one. Also merge legacy locations
            // (v1.0.9 'SafeSave Backups' subfolder, pre-v1.0.9 LocalAppData)
            // so older snapshots stay restorable.
            List<SnapshotInfo> infos = _context.Snapshots.ListSnapshotsInFolder(folder, _selectedProject)
                .OrderByDescending(s => s.Timestamp).ToList();
            AddLegacySnapshots(infos, System.IO.Path.Combine(folder, "SafeSave Backups", _selectedProject));
            AddLegacySnapshots(infos, System.IO.Path.Combine(
                SafeSave.Core.Models.EffectiveSettings.DefaultSnapshotFolder(), _selectedProject));
            infos = infos.OrderByDescending(s => s.Timestamp).ToList();
            foreach (SnapshotInfo info in infos)
            {
                Rows.Add(new SnapshotRowViewModel { Info = info });
            }
            HasSnapshots = Rows.Count > 0;
            OnPropertyChanged("HasNoSnapshots");
            SelectedSnapshot = Rows.Count > 0 ? Rows[0] : null; // newest selected (spec)
        }

        private void AddLegacySnapshots(List<SnapshotInfo> infos, string legacyFolder)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(legacyFolder) || !System.IO.Directory.Exists(legacyFolder)) return;
                foreach (SnapshotInfo legacy in _context.Snapshots.ListSnapshotsInFolder(legacyFolder, _selectedProject))
                {
                    bool duplicate = false;
                    foreach (SnapshotInfo existing in infos)
                    {
                        if (string.Equals(existing.FullPath, legacy.FullPath, StringComparison.OrdinalIgnoreCase))
                        {
                            duplicate = true;
                            break;
                        }
                    }
                    if (!duplicate) infos.Add(legacy);
                }
            }
            catch { }
        }
    }
}
