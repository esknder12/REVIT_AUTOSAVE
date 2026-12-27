using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using SafeSave.Core.Models;
using SafeSave.Core.Services;

namespace SafeSave.Engine
{
    /// <summary>Mutable per-document state. Guarded by the tracker's lock; the
    /// Document reference itself is only touched on the Revit UI thread.</summary>
    public class DocumentState
    {
        public string Key { get; set; }
        public Document Document { get; set; }
        public string Title { get; set; }
        public string PathName { get; set; }
        public ModelKind Kind { get; set; }
        public string CentralPath { get; set; }
        public bool IsCentralDirect { get; set; }

        public EffectiveSettings Settings { get; set; }

        public bool IsDirty { get; set; }
        public DateTime? FirstChangeTime { get; set; }
        public DateTime? LastSaveTime { get; set; }
        public DateTime? LastSnapshotTime { get; set; }
        public DateTime? LastSyncTime { get; set; }

        public bool SavePending { get; set; }
        public bool SyncPending { get; set; }
        public bool IsSaving { get; set; }
        public bool IsSyncing { get; set; }

        public DateTime? PostponeRetryAt { get; set; }
        public DateTime? SkipRetryAt { get; set; }
        public DateTime? SyncRetryAt { get; set; }
        public DateTime? SaveFailedAt { get; set; }
        public string LastError { get; set; }
        public string LastGateMessage { get; set; }
        public bool IsWaiting { get; set; }

        public TimeSpan SyncJitter { get; set; }
        public bool FirstRunQueued { get; set; }
        public bool CentralDirectWarned { get; set; }

        public bool IsWorksharedLocalCopy
        {
            get { return Kind == ModelKind.CentralLocalCopy; }
        }

        public bool IsCloud
        {
            get { return Kind == ModelKind.Cloud || Kind == ModelKind.CloudWorkshared; }
        }

        public ScheduleInput ToScheduleInput()
        {
            EffectiveSettings s = Settings ?? new EffectiveSettings();
            DateTime? retry = PostponeRetryAt;
            if (SkipRetryAt.HasValue && (!retry.HasValue || SkipRetryAt.Value > retry.Value))
            {
                retry = SkipRetryAt.Value;
            }
            return new ScheduleInput
            {
                Enabled = s.AutoSaveEnabled,
                IsDirtySinceSave = IsDirty,
                FirstChangeTime = FirstChangeTime,
                LastSaveTime = LastSaveTime,
                LastSyncTime = LastSyncTime,
                SyncEnabled = s.SyncEnabled,
                IsWorksharedLocalCopy = IsWorksharedLocalCopy || Kind == ModelKind.CloudWorkshared,
                SaveIntervalMinutes = s.SaveIntervalMinutes,
                SyncIntervalMinutes = s.SyncIntervalMinutes,
                SyncJitter = SyncJitter,
                PostponeRetryAt = retry,
                SyncRetryAt = SyncRetryAt,
                IsSaving = IsSaving || IsSyncing
            };
        }

        public StatusInput ToStatusInput()
        {
            EffectiveSettings s = Settings ?? new EffectiveSettings();
            return new StatusInput
            {
                EnabledForProject = s.AutoSaveEnabled,
                NeverSaved = Kind == ModelKind.UnsavedNew,
                IsSaving = IsSaving,
                IsSyncing = IsSyncing,
                IsWaitingToSave = IsWaiting,
                SaveFailedAt = SaveFailedAt,
                SyncRetryAt = SyncRetryAt
            };
        }
    }

    /// <summary>Immutable snapshot handed to the status panel.</summary>
    public class StatusSnapshot
    {
        public string Key { get; set; }
        public string Title { get; set; }
        public string PathName { get; set; }
        public ModelKind Kind { get; set; }
        public ProtectionState State { get; set; }
        public DateTime? LastSaveTime { get; set; }
        public DateTime? LastSnapshotTime { get; set; }
        public DateTime? LastSyncTime { get; set; }
        public TimeSpan? SaveCountdown { get; set; }
        public TimeSpan? SyncCountdown { get; set; }
        public bool ShowCountdown { get; set; }
        public bool SyncEnabled { get; set; }
        public string GateMessage { get; set; }
        public string LastError { get; set; }
    }

    /// <summary>
    /// Holds per-document dirty state and timers (spec: DocumentTracker).
    /// Changes arrive via DocumentChanged, resets via DocumentSaved /
    /// DocumentSynchronizedWithCentral. A document's entry is removed when it
    /// closes so no orphaned timer can save a dead document.
    /// All public members are thread-safe; the background scheduler only ever
    /// reads ScheduleInput copies produced here.
    /// </summary>
    public class DocumentTracker
    {
        private readonly object _lock = new object();
        private readonly Dictionary<Document, DocumentState> _byDocument =
            new Dictionary<Document, DocumentState>();
        private readonly Dictionary<string, DocumentState> _byKey =
            new Dictionary<string, DocumentState>(StringComparer.OrdinalIgnoreCase);

        private bool _busyOtherOperation;

        /// <summary>Raised (on the calling thread) whenever any state changes.</summary>
        public event Action StatusChanged;

        public bool BusyOtherOperation
        {
            get { lock (_lock) { return _busyOtherOperation; } }
        }

        public void SetBusyOtherOperation(bool busy)
        {
            lock (_lock)
            {
                if (_busyOtherOperation == busy) return;
                _busyOtherOperation = busy;
            }
            RaiseStatusChanged();
        }

        public DocumentState Register(Document doc, EffectiveSettings settings, ModelKind kind, string centralPath, bool isCentralDirect)
        {
            if (doc == null) return null;
            DocumentState state;
            lock (_lock)
            {
                if (_byDocument.TryGetValue(doc, out state))
                {
                    // Keep the freshest Document wrapper (registration routes
                    // differ: events, ribbon commands, application documents).
                    state.Document = doc;
                    state.Settings = settings;
                    state.Kind = kind;
                    state.CentralPath = centralPath;
                    state.IsCentralDirect = isCentralDirect;
                    state.Title = SafeTitle(doc);
                    state.PathName = SafePath(doc);
                    return state;
                }

                state = new DocumentState
                {
                    Key = "doc-" + Guid.NewGuid().ToString("N"),
                    Document = doc,
                    Title = SafeTitle(doc),
                    PathName = SafePath(doc),
                    Kind = kind,
                    CentralPath = centralPath,
                    IsCentralDirect = isCentralDirect,
                    Settings = settings,
                    SyncJitter = ComputeJitter(settings)
                };
                _byDocument[doc] = state;
                _byKey[state.Key] = state;
            }
            RaiseStatusChanged();
            return state;
        }

        public void Unregister(Document doc)
        {
            if (doc == null) return;
            lock (_lock)
            {
                DocumentState state;
                if (_byDocument.TryGetValue(doc, out state))
                {
                    _byDocument.Remove(doc);
                    _byKey.Remove(state.Key);
                }
            }
            RaiseStatusChanged();
        }

        public DocumentState FindByDocument(Document doc)
        {
            if (doc == null) return null;
            lock (_lock)
            {
                DocumentState state;
                return _byDocument.TryGetValue(doc, out state) ? state : null;
            }
        }

        public DocumentState FindByKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            lock (_lock)
            {
                DocumentState state;
                return _byKey.TryGetValue(key, out state) ? state : null;
            }
        }

        public List<DocumentState> SnapshotStates()
        {
            lock (_lock)
            {
                return new List<DocumentState>(_byDocument.Values);
            }
        }

        /// <summary>Thread-safe schedule copy for the background scheduler.</summary>
        public ScheduleInput GetScheduleInput(string key)
        {
            lock (_lock)
            {
                DocumentState state;
                if (key != null && _byKey.TryGetValue(key, out state))
                {
                    return state.ToScheduleInput();
                }
                return null;
            }
        }

        public List<string> SnapshotKeys()
        {
            lock (_lock)
            {
                return new List<string>(_byKey.Keys);
            }
        }

        public void RefreshClassification(Document doc, EffectiveSettings settings, ModelKind kind, string centralPath, bool isCentralDirect)
        {
            lock (_lock)
            {
                DocumentState state;
                if (doc != null && _byDocument.TryGetValue(doc, out state))
                {
                    state.Settings = settings;
                    state.Kind = kind;
                    state.CentralPath = centralPath;
                    state.IsCentralDirect = isCentralDirect;
                    state.Title = SafeTitle(doc);
                    state.PathName = SafePath(doc);
                    state.SyncJitter = ComputeJitter(settings, state.Key);
                }
            }
            RaiseStatusChanged();
        }

        public void MarkChanged(Document doc)
        {
            lock (_lock)
            {
                DocumentState state;
                if (doc == null || !_byDocument.TryGetValue(doc, out state)) return;
                if (!state.IsDirty)
                {
                    state.IsDirty = true;
                    state.FirstChangeTime = DateTime.Now;
                }
                // A fresh change after a postponed attempt retries promptly;
                // a hard skip (never saved, disk full, ...) does not.
                state.PostponeRetryAt = null;
                state.IsWaiting = false;
                state.SaveFailedAt = null;
            }
            RaiseStatusChanged();
        }

        public void MarkSaved(DocumentState state, DateTime when)
        {
            lock (_lock)
            {
                if (state == null) return;
                state.IsDirty = false;
                state.FirstChangeTime = null;
                state.LastSaveTime = when;
                state.SavePending = false;
                state.PostponeRetryAt = null;
                state.SkipRetryAt = null;
                state.IsWaiting = false;
                state.SaveFailedAt = null;
                state.LastError = null;
                state.LastGateMessage = null;
                state.PathName = SafePath(state.Document);
            }
            RaiseStatusChanged();
        }

        public void MarkSynced(DocumentState state, DateTime when)
        {
            lock (_lock)
            {
                if (state == null) return;
                state.LastSyncTime = when;
                state.SyncPending = false;
                state.SyncRetryAt = null;
            }
            RaiseStatusChanged();
        }

        public void MarkSnapshotDone(DocumentState state, DateTime when)
        {
            lock (_lock)
            {
                if (state != null)
                {
                    state.LastSnapshotTime = when;
                }
            }
            RaiseStatusChanged();
        }

        public bool TryMarkPending(DocumentState state, bool save, bool sync)
        {
            lock (_lock)
            {
                if (state == null) return false;
                if (save)
                {
                    if (state.SavePending || state.IsSaving) return false;
                    state.SavePending = true;
                }
                if (sync)
                {
                    if (state.SyncPending || state.IsSyncing) return false;
                    state.SyncPending = true;
                }
                return true;
            }
        }

        public void ClearPending(DocumentState state)
        {
            lock (_lock)
            {
                if (state == null) return;
                state.SavePending = false;
                state.SyncPending = false;
            }
        }

        public void SetSaving(DocumentState state, bool saving)
        {
            lock (_lock) { if (state != null) state.IsSaving = saving; }
            RaiseStatusChanged();
        }

        public void SetSyncing(DocumentState state, bool syncing)
        {
            lock (_lock) { if (state != null) state.IsSyncing = syncing; }
            RaiseStatusChanged();
        }

        public void MarkWaiting(DocumentState state, DateTime retryAt, string message)
        {
            lock (_lock)
            {
                if (state == null) return;
                state.PostponeRetryAt = retryAt;
                state.IsWaiting = true;
                state.LastGateMessage = message;
                state.SavePending = false;
                state.SyncPending = false;
            }
            RaiseStatusChanged();
        }

        public void MarkSkipped(DocumentState state, DateTime retryAt, string message)
        {
            lock (_lock)
            {
                if (state == null) return;
                state.SkipRetryAt = retryAt;
                state.IsWaiting = false;
                state.LastGateMessage = message;
                state.SavePending = false;
                state.SyncPending = false;
            }
            RaiseStatusChanged();
        }

        public void MarkSaveFailed(DocumentState state, string error)
        {
            lock (_lock)
            {
                if (state == null) return;
                state.SaveFailedAt = DateTime.Now;
                state.LastError = error;
                state.SavePending = false;
                state.SyncPending = false;
                // Retry like a skip, not every second.
                state.SkipRetryAt = DateTime.Now.AddMinutes(5);
            }
            RaiseStatusChanged();
        }

        public void MarkSyncFailed(DocumentState state, DateTime retryAt, string error)
        {
            lock (_lock)
            {
                if (state == null) return;
                state.SyncRetryAt = retryAt;
                state.LastError = error;
                state.SyncPending = false;
            }
            RaiseStatusChanged();
        }

        public StatusSnapshot GetStatusSnapshot(string key, DateTime now)
        {
            lock (_lock)
            {
                DocumentState state;
                if (key == null || !_byKey.TryGetValue(key, out state))
                {
                    return null;
                }
                EffectiveSettings settings = state.Settings ?? new EffectiveSettings();
                DueDecision due = DueCalculator.Evaluate(state.ToScheduleInput(), now);
                return new StatusSnapshot
                {
                    Key = state.Key,
                    Title = state.Title,
                    PathName = state.PathName,
                    Kind = state.Kind,
                    State = StatusStateCalculator.Compute(state.ToStatusInput(), now),
                    LastSaveTime = state.LastSaveTime,
                    LastSnapshotTime = state.LastSnapshotTime,
                    LastSyncTime = state.LastSyncTime,
                    SaveCountdown = due.SaveCountdown,
                    SyncCountdown = due.SyncCountdown,
                    ShowCountdown = settings.ShowCountdown,
                    SyncEnabled = settings.SyncEnabled,
                    GateMessage = state.LastGateMessage,
                    LastError = state.LastError
                };
            }
        }

        /// <summary>
        /// Small deterministic random delay (0..SyncJitterMaxSeconds) so several
        /// PCs do not sync at the same moment. Stable for a doc+machine pair.
        /// </summary>
        public static TimeSpan ComputeJitter(EffectiveSettings settings)
        {
            return ComputeJitter(settings, Environment.MachineName);
        }

        public static TimeSpan ComputeJitter(EffectiveSettings settings, string seed)
        {
            int max = settings != null ? settings.SyncJitterMaxSeconds : 90;
            if (max <= 0) return TimeSpan.Zero;
            string basis = (seed ?? string.Empty) + "|" + Environment.UserName;
            int hash = 0;
            foreach (char c in basis)
            {
                hash = (hash * 31) + c;
            }
            long h = hash;
            if (h < 0) h = -h;
            int seconds = (int)(h % (max + 1));
            return TimeSpan.FromSeconds(seconds);
        }

        private void RaiseStatusChanged()
        {
            try
            {
                Action handler = StatusChanged;
                if (handler != null)
                {
                    handler();
                }
            }
            catch
            {
                // Status subscribers must never take the tracker down.
            }
        }

        private static string SafeTitle(Document doc)
        {
            try { return doc.Title ?? string.Empty; }
            catch { return string.Empty; }
        }

        private static string SafePath(Document doc)
        {
            try { return doc.PathName ?? string.Empty; }
            catch { return string.Empty; }
        }
    }
}
