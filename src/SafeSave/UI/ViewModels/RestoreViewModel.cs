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
            _snapshotRoot = _context.GetSettingsForActiveOrGlobal().ResolvedSnapshotFolder;
            Projects.Clear();
            foreach (string name in _context.Snapshots.ListProjectNames(_snapshotRoot))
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
            string folder = System.IO.Path.Combine(_snapshotRoot, _selectedProject);
            List<SnapshotInfo> infos = _context.Snapshots.ListSnapshotsInFolder(folder)
                .OrderByDescending(s => s.Timestamp).ToList();
            foreach (SnapshotInfo info in infos)
            {
                Rows.Add(new SnapshotRowViewModel { Info = info });
            }
            HasSnapshots = Rows.Count > 0;
            OnPropertyChanged("HasNoSnapshots");
            SelectedSnapshot = Rows.Count > 0 ? Rows[0] : null; // newest selected (spec)
        }
    }
}
