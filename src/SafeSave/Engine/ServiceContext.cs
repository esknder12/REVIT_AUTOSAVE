using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SafeSave.Core.Models;
using SafeSave.Core.Services;
using SafeSave.Resources;

namespace SafeSave.Engine
{
    public enum SaveRequestKind
    {
        AutoSave,
        ManualSave,
        SyncOnly,
        SaveAndSync,
        FirstRun,
        ApplyBackupCount
    }

    /// <summary>
    /// One queued unit of Revit-API work. Background threads only ever create
    /// these; <see cref="SaveEventHandler"/> executes them on the UI thread.
    /// </summary>
    public class SaveRequest
    {
        public string DocumentKey { get; set; }
        public SaveRequestKind Kind { get; set; }
        public bool Force { get; set; }
        public int BackupCount { get; set; }
        public bool BackupCountConfirmed { get; set; }
    }

    /// <summary>
    /// Wires every component together (spec: Technical design) and owns the
    /// ExternalEvent that is the only bridge from background threads to the
    /// Revit API. A background timer must never call the Revit API directly.
    /// </summary>
    public class ServiceContext : IDisposable
    {
        private readonly object _activityLock = new object();
        private readonly List<ActivityEntry> _activity = new List<ActivityEntry>();
        private string _activeDocumentKey;
        private volatile bool _shutdown;

        public ServiceContext()
        {
            // The logger needs the configured log folder, which needs settings;
            // create settings with a default-folder logger first, then retarget it.
            Logger = new Logger(null);
            Settings = new SettingsStore(Logger);
            Logger.Folder = Settings.LoadEffectiveGlobal().ResolvedLogFolder;

            Tracker = new DocumentTracker();
            Gate = new SafetyGate();
            Snapshots = new SnapshotService(Logger);
            Cleanup = new CleanupService(Logger);

            SaveHandler = new SaveEventHandler(this);
            SaveEvent = ExternalEvent.Create(SaveHandler);

            Scheduler = new SchedulerService(Tracker, OnSchedulerDue);

            Tracker.StatusChanged += delegate { RaiseStatusChanged(); };
        }

        public Logger Logger { get; private set; }
        public SettingsStore Settings { get; private set; }
        public DocumentTracker Tracker { get; private set; }
        public SafetyGate Gate { get; private set; }
        public SnapshotService Snapshots { get; private set; }
        public CleanupService Cleanup { get; private set; }
        public SchedulerService Scheduler { get; private set; }
        public SaveEventHandler SaveHandler { get; private set; }
        public ExternalEvent SaveEvent { get; private set; }

        /// <summary>Latest UIApplication seen (startup events, commands, handler).</summary>
        public UIApplication UiApp { get; set; }

        /// <summary>True once Shutdown() ran: no new work may be queued or
        /// executed after this point (Revit is closing) - v1.0.16.</summary>
        public bool IsShutdown
        {
            get { return _shutdown; }
        }

        public string ActiveDocumentKey
        {
            get { return _activeDocumentKey; }
        }

        /// <summary>Raised on the calling thread whenever the UI should refresh.</summary>
        public event Action StatusChanged;

        /// <summary>Raised whenever the activity list changes.</summary>
        public event Action ActivityChanged;

        public void Start()
        {
            Scheduler.Start();
            Logger.Info("ServiceContext", "SafeSave started. Licensed: " + Licensing.LicenseGate.IsLicensed());
        }

        public void Shutdown()
        {
            _shutdown = true;
            try { Scheduler.Stop(); }
            catch { }
            Logger.Info("ServiceContext", "SafeSave stopped.");
        }

        public void Dispose()
        {
            Shutdown();
        }

        // ------------------------------------------------------------------
        // Document lifecycle (called from Revit events / commands, UI thread)
        // ------------------------------------------------------------------

        public DocumentState RegisterDocument(Document doc)
        {
            if (doc == null) return null;
            string centralPath;
            bool isCentralDirect;
            ModelKind kind = ModelClassifier.Classify(doc, out centralPath, out isCentralDirect);
            EffectiveSettings settings = GetSettingsFor(doc);
            DocumentState state = Tracker.Register(doc, settings, kind, centralPath, isCentralDirect);
            SetActiveDocument(doc);
            MaybeQueueFirstRun(state);
            return state;
        }

        public void UnregisterDocument(Document doc)
        {
            if (doc == null) return;
            DocumentState state = Tracker.FindByDocument(doc);
            Tracker.Unregister(doc);
            if (state != null && string.Equals(state.Key, _activeDocumentKey, StringComparison.OrdinalIgnoreCase))
            {
                DocumentState next = Tracker.SnapshotStates().FirstOrDefault();
                _activeDocumentKey = next != null ? next.Key : null;
                RaiseStatusChanged();
            }
        }

        public void SetActiveDocument(Document doc)
        {
            if (doc == null) return;
            DocumentState state = Tracker.FindByDocument(doc);
            if (state == null)
            {
                state = RegisterDocument(doc);
                return;
            }
            if (!string.Equals(state.Key, _activeDocumentKey, StringComparison.OrdinalIgnoreCase))
            {
                _activeDocumentKey = state.Key;
                RaiseStatusChanged();
            }
        }

        public DocumentState GetActiveState()
        {
            return Tracker.FindByKey(_activeDocumentKey);
        }

        public StatusSnapshot GetActiveStatusSnapshot()
        {
            return Tracker.GetStatusSnapshot(_activeDocumentKey, DateTime.Now);
        }

        public void OnDocumentChanged(Document doc)
        {
            Tracker.MarkChanged(doc);
        }

        public void HandleDocumentSaved(Document doc)
        {
            DocumentState state = Tracker.FindByDocument(doc);
            if (state == null) return;
            bool byUs = state.IsSaving || state.IsSyncing;
            Tracker.MarkSaved(state, DateTime.Now);
            RefreshDocumentSettings(doc);
            if (!byUs)
            {
                AddActivity(ActivityKind.Saved,
                    string.Format(Strings.Activity_SavedManual, DisplayTitle(state), DateTime.Now.ToString("HH:mm")));
                MaybeQueueFirstRun(state);
            }
        }

        public void HandleDocumentSynchronized(Document doc)
        {
            DocumentState state = Tracker.FindByDocument(doc);
            if (state == null) return;
            bool byUs = state.IsSyncing;
            Tracker.MarkSynced(state, DateTime.Now);
            state.IsDirty = false;
            if (!byUs)
            {
                AddActivity(ActivityKind.Sync,
                    string.Format(Strings.Activity_Synced, DisplayTitle(state), DateTime.Now.ToString("HH:mm")));
            }
        }

        public void RefreshDocumentSettings(Document doc)
        {
            if (doc == null) return;
            string centralPath;
            bool isCentralDirect;
            ModelKind kind = ModelClassifier.Classify(doc, out centralPath, out isCentralDirect);
            EffectiveSettings settings = GetSettingsFor(doc);
            Tracker.RefreshClassification(doc, settings, kind, centralPath, isCentralDirect);
        }

        public void RefreshAllDocumentSettings()
        {
            foreach (DocumentState state in Tracker.SnapshotStates())
            {
                try { RefreshDocumentSettings(state.Document); }
                catch { }
            }
            RaiseStatusChanged();
        }

        // ------------------------------------------------------------------
        // Settings helpers
        // ------------------------------------------------------------------

        public EffectiveSettings GetSettingsFor(Document doc)
        {
            if (doc == null)
            {
                return Settings.LoadEffectiveGlobal();
            }
            string path = null;
            string title = null;
            try { path = doc.PathName; } catch { }
            try { title = doc.Title; } catch { }
            return Settings.LoadEffectiveFor(path, title);
        }

        public EffectiveSettings GetSettingsForActiveOrGlobal()
        {
            DocumentState state = GetActiveState();
            if (state != null && state.Document != null)
            {
                return GetSettingsFor(state.Document);
            }
            return Settings.LoadEffectiveGlobal();
        }

        public bool? GetProjectEnabled(Document doc)
        {
            if (doc == null) return null;
            string path = SafePath(doc);
            ProjectSettingsFile pf = Settings.GetProjectSettings(path, SafeTitle(doc), false);
            if (pf == null || pf.Values == null) return null;
            return pf.Values.AutoSaveEnabled;
        }

        public void SetProjectEnabled(Document doc, bool enabled)
        {
            if (doc == null) return;
            string path = SafePath(doc);
            string title = SafeTitle(doc);
            ProjectSettingsFile pf = Settings.GetProjectSettings(path, title, true);
            if (pf == null)
            {
                pf = new ProjectSettingsFile { ProjectPath = path ?? string.Empty, Values = new SettingsLayer() };
            }
            if (pf.Values == null) pf.Values = new SettingsLayer();
            pf.Values.AutoSaveEnabled = enabled;
            Settings.SaveProjectSettingsFor(path, title, pf);
            RefreshDocumentSettings(doc);
        }

        /// <summary>Settings dialog Save: user layer + keep the active project toggle in sync.</summary>
        public void ApplySettingsDialog(EffectiveSettings effective, Document activeDoc)
        {
            Settings.SaveUser(SettingsLayer.FromEffective(effective));
            if (activeDoc != null)
            {
                ProjectSettingsFile pf = Settings.GetProjectSettings(SafePath(activeDoc), SafeTitle(activeDoc), false);
                if (pf != null && pf.FirstRunDecided)
                {
                    // The General tab switch is the per-project toggle for this document.
                    SetProjectEnabled(activeDoc, effective.AutoSaveEnabled);
                }
            }
            RefreshAllDocumentSettings();
        }

        // ------------------------------------------------------------------
        // Work requests (safe to call from any thread: they only raise events)
        // ------------------------------------------------------------------

        public void RequestSave(string documentKey, SaveRequestKind kind, bool force)
        {
            QueueRequest(new SaveRequest { DocumentKey = documentKey, Kind = kind, Force = force });
        }

        public void RequestApplyBackupCount(string documentKey, int backupCount, bool confirmed)
        {
            QueueRequest(new SaveRequest
            {
                DocumentKey = documentKey,
                Kind = SaveRequestKind.ApplyBackupCount,
                BackupCount = backupCount,
                BackupCountConfirmed = confirmed
            });
        }

        public void QueueRequest(SaveRequest request)
        {
            if (request == null || _shutdown) return;
            SaveHandler.Enqueue(request);
            Logger.Info("ServiceContext",
                "Queued " + request.Kind + " for document " + request.DocumentKey + ".");
            try { SaveEvent.Raise(); }
            catch (Exception ex) { Logger.Warn("ServiceContext", "ExternalEvent.Raise failed: " + ex.Message); }
        }

        private void OnSchedulerDue(string documentKey, bool saveDue, bool syncDue)
        {
            DocumentState state = Tracker.FindByKey(documentKey);
            if (state == null) return;
            if (!Tracker.TryMarkPending(state, saveDue, syncDue))
            {
                return;
            }
            SaveRequestKind kind = saveDue && syncDue
                ? SaveRequestKind.SaveAndSync
                : (syncDue ? SaveRequestKind.SyncOnly : SaveRequestKind.AutoSave);
            QueueRequest(new SaveRequest { DocumentKey = documentKey, Kind = kind, Force = false });
        }

        private void MaybeQueueFirstRun(DocumentState state)
        {
            if (state == null || state.Document == null) return;
            if (state.FirstRunQueued) return;
            EffectiveSettings settings = state.Settings ?? GetSettingsFor(state.Document);
            if (!settings.AutoSaveEnabled || !settings.FirstRunPromptEnabled) return;
            if (string.IsNullOrWhiteSpace(SafePath(state.Document))) return;
            if (state.Kind == ModelKind.FamilyDocument || state.Kind == ModelKind.Linked) return;

            ProjectSettingsFile pf = Settings.GetProjectSettings(SafePath(state.Document), SafeTitle(state.Document), false);
            if (pf != null && pf.FirstRunDecided) return;

            state.FirstRunQueued = true;
            QueueRequest(new SaveRequest { DocumentKey = state.Key, Kind = SaveRequestKind.FirstRun });
        }

        // ------------------------------------------------------------------
        // Activity log (status panel "Recent activity")
        // ------------------------------------------------------------------

        public void AddActivity(ActivityKind kind, string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            ActivityEntry entry = new ActivityEntry { Time = DateTime.Now, Kind = kind, Message = message };
            lock (_activityLock)
            {
                _activity.Insert(0, entry);
                while (_activity.Count > 50)
                {
                    _activity.RemoveAt(_activity.Count - 1);
                }
            }
            Action handler = ActivityChanged;
            if (handler != null)
            {
                try { handler(); }
                catch { }
            }
        }

        public List<ActivityEntry> ActivitySnapshot()
        {
            lock (_activityLock)
            {
                return new List<ActivityEntry>(_activity);
            }
        }

        // ------------------------------------------------------------------
        // Opening documents (restore) - called on the UI thread
        // ------------------------------------------------------------------

        public void OpenDocumentCopy(string path)
        {
            if (UiApp == null || string.IsNullOrWhiteSpace(path)) return;
            try { UiApp.OpenAndActivateDocument(path); }
            catch { }
        }

        /// <summary>
        /// Snapshot folder per project name (v1.0.9 beside-file default):
        /// open projects resolve through their own file location; projects
        /// that are not open are still listed when a custom shared snapshot
        /// folder is configured.
        /// </summary>
        public Dictionary<string, string> GetSnapshotFoldersByProject()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DocumentState state in Tracker.SnapshotStates())
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(state.PathName)) continue;
                    string fileName = System.IO.Path.GetFileName(state.PathName);
                    EffectiveSettings settings = state.Settings ?? GetSettingsForActiveOrGlobal();
                    string root = Snapshots.GetSnapshotRoot(state.PathName, settings);
                    string folderName = Snapshots.ProjectFolderName(fileName);
                    if (!map.ContainsKey(folderName))
                    {
                        map[folderName] = root;
                    }
                }
                catch { }
            }
            try
            {
                // Custom shared folder is flat (v1.0.12): discover projects
                // from snapshot filename prefixes parsed in that folder.
                string customRoot = GetSettingsForActiveOrGlobal().SnapshotFolder;
                if (!string.IsNullOrWhiteSpace(customRoot) && System.IO.Directory.Exists(customRoot))
                {
                    foreach (string file in System.IO.Directory.GetFiles(customRoot))
                    {
                        SafeSave.Core.Services.SnapshotInfo info;
                        if (SafeSave.Core.Services.SnapshotNaming.TryParseSnapshotFileName(
                                System.IO.Path.GetFileName(file), out info) &&
                            info != null && !string.IsNullOrWhiteSpace(info.ProjectName) &&
                            !map.ContainsKey(info.ProjectName))
                        {
                            map[info.ProjectName] = customRoot;
                        }
                    }
                }
            }
            catch { }
            return map;
        }

        public List<string> GetCentralPathsOfOpenDocuments()
        {
            List<string> paths = new List<string>();
            foreach (DocumentState state in Tracker.SnapshotStates())
            {
                try
                {
                    if (state.Kind == ModelKind.CentralLocalCopy ||
                        state.Kind == ModelKind.CentralOpenedDirectly ||
                        state.Kind == ModelKind.CloudWorkshared)
                    {
                        if (!string.IsNullOrWhiteSpace(state.CentralPath)) paths.Add(state.CentralPath);
                        if (!string.IsNullOrWhiteSpace(state.PathName)) paths.Add(state.PathName);
                    }
                }
                catch { }
            }
            return paths;
        }

        // ------------------------------------------------------------------
        // Text helpers for skip / postpone reasons (all interface text in resx)
        // ------------------------------------------------------------------

        public static string DisplayTitle(DocumentState state)
        {
            if (state == null) return string.Empty;
            if (!string.IsNullOrWhiteSpace(state.Title)) return state.Title;
            if (!string.IsNullOrWhiteSpace(state.PathName))
            {
                try { return System.IO.Path.GetFileName(state.PathName); }
                catch { }
            }
            return Strings.Prompt_WarningTitle;
        }

        public static string DescribeSkip(SkipReason reason)
        {
            switch (reason)
            {
                case SkipReason.NeverSaved: return Strings.Reason_NeverSaved;
                case SkipReason.ReadOnly: return Strings.Reason_ReadOnly;
                case SkipReason.Detached: return Strings.Reason_Detached;
                case SkipReason.Linked: return Strings.Reason_Linked;
                case SkipReason.FamilyDocument: return Strings.Reason_Family;
                case SkipReason.CentralOpenedDirectly: return Strings.Reason_CentralDirect;
                case SkipReason.DiskFull: return Strings.Reason_DiskFull;
                default: return Strings.Reason_BusyOther;
            }
        }

        public static string DescribePostpone(PostponeReason reason)
        {
            switch (reason)
            {
                case PostponeReason.EditModeActive: return Strings.Reason_EditMode;
                case PostponeReason.TransactionActive: return Strings.Reason_Transaction;
                case PostponeReason.CommandOrDialogActive: return Strings.Reason_CommandActive;
                case PostponeReason.BusyOtherOperation: return Strings.Reason_BusyOther;
                case PostponeReason.AlreadySaving: return Strings.Reason_AlreadySaving;
                default: return Strings.Reason_CommandActive;
            }
        }

        public static string DescribeModelKind(ModelKind kind)
        {
            switch (kind)
            {
                case ModelKind.Local: return Strings.Model_Local;
                case ModelKind.CentralLocalCopy: return Strings.Model_CentralLocalCopy;
                case ModelKind.CentralOpenedDirectly: return Strings.Model_CentralDirect;
                case ModelKind.Cloud: return Strings.Model_Cloud;
                case ModelKind.CloudWorkshared: return Strings.Model_CloudWorkshared;
                case ModelKind.Linked: return Strings.Model_Linked;
                case ModelKind.FamilyDocument: return Strings.Model_Family;
                case ModelKind.Detached: return Strings.Model_Detached;
                case ModelKind.UnsavedNew: return Strings.Model_Unsaved;
                default: return Strings.Model_None;
            }
        }

        private void RaiseStatusChanged()
        {
            Action handler = StatusChanged;
            if (handler == null) return;
            try { handler(); }
            catch { }
        }

        private static string SafePath(Document doc)
        {
            try { return doc.PathName ?? string.Empty; }
            catch { return string.Empty; }
        }

        private static string SafeTitle(Document doc)
        {
            try { return doc.Title ?? string.Empty; }
            catch { return string.Empty; }
        }
    }
}
