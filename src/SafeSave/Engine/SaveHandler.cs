using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SafeSave.Core.Models;
using SafeSave.Core.Services;
using SafeSave.Resources;
using SafeSave.UI;
using SafeSave.UI.Views;
using ActivityKind = SafeSave.Core.Models.ActivityKind;

namespace SafeSave.Engine
{
    /// <summary>
    /// Runs every Revit API save/sync call (spec: SaveHandler, IExternalEventHandler).
    /// Background threads only enqueue <see cref="SaveRequest"/>s and raise the
    /// ExternalEvent; everything in here happens on Revit's UI thread, and every
    /// path is wrapped so a failure can never take Revit down.
    ///
    /// Save flow:
    ///   resolve document -> refresh classification/settings -> SafetyGate ->
    ///   (skip: tell why, retry later) / (postpone: "Finish your command to save",
    ///   retry after the idle wait) / (allow: show the locking Saving window modeless,
    ///   save [+ sync], always close the window, then snapshot in the background).
    /// </summary>
    public class SaveEventHandler : IExternalEventHandler
    {
        private readonly ServiceContext _context;
        private readonly object _queueLock = new object();
        private readonly Queue<SaveRequest> _queue = new Queue<SaveRequest>();
        private int _executing;

        public SaveEventHandler(ServiceContext context)
        {
            _context = context;
        }

        public string GetName()
        {
            return "SafeSave";
        }

        public void Enqueue(SaveRequest request)
        {
            if (request == null) return;
            lock (_queueLock)
            {
                _queue.Enqueue(request);
            }
        }

        public void Execute(UIApplication uiApp)
        {
            // v1.0.16: never start work while Revit is shutting down - the
            // UI/document world is being torn down under us.
            if (uiApp == null || _context.IsShutdown) return;
            // v1.0.3 freeze fix: never run two Execute passes at once. A nested
            // message pump (dialogs, dispatcher work) can make Revit re-enter
            // this handler while the outer pass is still on the stack; nesting
            // a second save inside the first can freeze/crash Revit. The outer
            // pass drains the queue until empty, so returning here is safe:
            // anything queued meanwhile is processed by the outer pass.
            if (System.Threading.Interlocked.Exchange(ref _executing, 1) == 1)
            {
                try
                {
                    _context.Logger.Warn("SaveHandler",
                        "Re-entrant ExternalEvent Execute ignored; outer pass will drain the queue.");
                }
                catch { }
                return;
            }
            try
            {
                _context.UiApp = uiApp;
                int queuedAtStart;
                lock (_queueLock)
                {
                    queuedAtStart = _queue.Count;
                }
                _context.Logger.Info("SaveHandler",
                    "ExternalEvent Execute: " + queuedAtStart + " request(s) queued.");
                while (true)
                {
                    SaveRequest request;
                    lock (_queueLock)
                    {
                        if (_queue.Count == 0) break;
                        request = _queue.Dequeue();
                    }
                    try
                    {
                        Process(uiApp, request);
                    }
                    catch (Exception ex)
                    {
                        _context.Logger.Error("SaveHandler", "Request " + request.Kind + " failed unexpectedly.", ex);
                    }
                }
            }
            catch (Exception ex)
            {
                try { _context.Logger.Error("SaveHandler", "Execute failed.", ex); }
                catch { }
            }
            finally
            {
                System.Threading.Interlocked.Exchange(ref _executing, 0);
            }
        }

        private void Process(UIApplication uiApp, SaveRequest request)
        {
            DocumentState state = _context.Tracker.FindByKey(request.DocumentKey);
            if (state == null)
            {
                _context.Logger.Warn("SaveHandler",
                    "Request " + request.Kind + " dropped: no tracked document for key " +
                    request.DocumentKey + ".");
                return;
            }
            Document doc = ResolveDocument(uiApp, state);
            if (doc == null)
            {
                _context.Logger.Warn("SaveHandler",
                    "Request " + request.Kind + " dropped: document '" +
                    ServiceContext.DisplayTitle(state) + "' not found among open documents.");
                _context.Tracker.ClearPending(state);
                return;
            }
            state.Document = doc;
            // Deliberately do not steal "active document" here: an automatic save
            // of a background project must not move the user's panel away from
            // the project they are looking at.
            _context.RefreshDocumentSettings(doc);
            state = _context.Tracker.FindByKey(request.DocumentKey) ?? state;

            _context.Logger.Info("SaveHandler",
                "Processing " + request.Kind + " for " + ServiceContext.DisplayTitle(state) + ".");
            switch (request.Kind)
            {
                case SaveRequestKind.FirstRun:
                    DoFirstRun(state);
                    break;
                case SaveRequestKind.ApplyBackupCount:
                    DoApplyBackupCount(uiApp, state, request.BackupCount, request.BackupCountConfirmed);
                    break;
                default:
                    DoSaveOrSync(uiApp, state, request);
                    break;
            }
        }

        // ------------------------------------------------------------------
        private void DoSaveOrSync(UIApplication uiApp, DocumentState state, SaveRequest request)
        {
            Document doc = state.Document;
            EffectiveSettings settings = state.Settings ?? _context.GetSettingsFor(doc);
            bool manual = request.Kind == SaveRequestKind.ManualSave || request.Force;
            bool wantsSync = request.Kind == SaveRequestKind.SyncOnly || request.Kind == SaveRequestKind.SaveAndSync;
            bool wantsSave = request.Kind != SaveRequestKind.SyncOnly;
            string title = ServiceContext.DisplayTitle(state);

            if (manual && request.Kind == SaveRequestKind.ManualSave && !wantsSync)
            {
                if (!IsModified(doc, state))
                {
                    _context.Logger.Info("SaveHandler",
                        "Nothing to save for " + title + " (document not modified).");
                    _context.AddActivity(ActivityKind.Info, string.Format(Strings.Activity_NoChanges, title));
                    _context.Tracker.ClearPending(state);
                    return;
                }
            }

            GateResult gate = _context.Gate.Evaluate(doc, state, settings, _context.Tracker.BusyOtherOperation);
            if (gate.Outcome == GateOutcome.Skip)
            {
                HandleSkip(uiApp, state, gate, manual);
                return;
            }
            if (gate.Outcome == GateOutcome.Postpone)
            {
                HandlePostpone(state, gate, settings);
                return;
            }

            // Allowed: save at once. v1.0.6: deliberately NO popup window
            // around the save - showing our own window from the ExternalEvent
            // handler while Revit saves was implicated in the fatal crashes,
            // and Revit shows its own save progress anyway.
            _context.Logger.Info("SaveHandler",
                "Gate allowed " + request.Kind + " for " + title + "; saving now.");
            bool syncFailed = false;
            string syncError = null;
            Exception saveError = null;
            Stopwatch watch = Stopwatch.StartNew();

            _context.Tracker.SetSaving(state, wantsSave);
            _context.Tracker.SetSyncing(state, wantsSync);
            try
            {
                if (wantsSave)
                {
                    DoSave(doc, state);
                }
                if (wantsSync)
                {
                    try
                    {
                        DoSync(uiApp, doc, settings);
                        _context.Tracker.MarkSynced(state, DateTime.Now);
                        _context.AddActivity(ActivityKind.Sync,
                            string.Format(Strings.Activity_Synced, title, DateTime.Now.ToString("HH:mm")));
                    }
                    catch (Exception ex)
                    {
                        // Server busy/unreachable: the local save stands, retry later,
                        // no blocking dialog (spec: Server co-working).
                        syncFailed = true;
                        syncError = ex.Message;
                        DateTime retryAt = DateTime.Now.AddMinutes(Math.Max(1, settings.SyncRetryMinutes));
                        _context.Tracker.MarkSyncFailed(state, retryAt,
                            string.Format(Strings.State_SyncFailedDetail, retryAt.ToString("HH:mm")));
                        _context.AddActivity(ActivityKind.SyncFailed,
                            string.Format(Strings.Activity_SyncFailed, title, retryAt.ToString("HH:mm")));
                        _context.Logger.Warn("SaveHandler", "Sync failed for " + title + ": " + ex.Message);
                    }
                }

                // Only a completed local save clears the dirty flag. A sync-only
                // request whose sync failed has NOT saved locally (SaveLocalAfter
                // never ran), so the dirty state must survive for the scheduler.
                if (wantsSave || !syncFailed)
                {
                    _context.Tracker.MarkSaved(state, DateTime.Now);
                }
                if (wantsSave && !wantsSync)
                {
                    string fmt = request.Kind == SaveRequestKind.ManualSave
                        ? Strings.Activity_SavedManual
                        : Strings.Activity_SavedAuto;
                    _context.AddActivity(ActivityKind.Saved,
                        string.Format(fmt, title, DateTime.Now.ToString("HH:mm")));
                }
                if (manual && wantsSync && !syncFailed && request.Kind == SaveRequestKind.SyncOnly)
                {
                    // SyncOnly already logged its Synced activity above.
                }
            }
            catch (Exception ex)
            {
                saveError = ex;
            }
            finally
            {
                watch.Stop();
                _context.Tracker.SetSaving(state, false);
                _context.Tracker.SetSyncing(state, false);
            }

            if (saveError != null && IsTransactionPhasesError(saveError))
            {
                // v1.0.15: "Unable to close all open transaction phases!"
                // means an edit session (sketch / in-place edit, or another
                // add-in's transaction) is still open although the gate's
                // IsModifiable/edit-mode checks missed it (in-place edit is
                // undetectable on Revit < 2025.3). Temporary, not a failure:
                // postpone and retry automatically until the user finishes
                // the edit; the save then happens on its own. Previously
                // this showed "Save failed" every interval and never saved.
                _context.Logger.Info("SaveHandler",
                    "Save of " + title + " postponed (open transaction phases): " + saveError.Message);
                HandlePostpone(state, GateResult.Postponed(PostponeReason.TransactionActive), settings);
                return;
            }

            if (saveError != null)
            {
                _context.Tracker.MarkSaveFailed(state, saveError.Message);
                _context.AddActivity(ActivityKind.Error,
                    string.Format(Strings.Activity_SaveFailed, title, saveError.Message));
                _context.Logger.Error("SaveHandler", "Save failed for " + title, saveError);
                if (manual)
                {
                    TaskDialog.Show(Strings.Prompt_WarningTitle,
                        string.Format(Strings.Activity_SaveFailed, title, saveError.Message));
                }
                return;
            }

            if (watch.Elapsed.TotalSeconds >= 30)
            {
                _context.AddActivity(ActivityKind.Info,
                    string.Format(Strings.Activity_SlowSave, title, watch.Elapsed.ToString(@"mm\:ss")));
            }

            // Snapshot in the background after the window has released Revit.
            // (Skipped only when a sync-only attempt failed before any local save.)
            if (wantsSave || !syncFailed)
            {
                SnapshotKind snapshotKind = request.Kind == SaveRequestKind.ManualSave
                    ? SnapshotKind.ManualSave
                    : (wantsSync ? SnapshotKind.Sync : SnapshotKind.AutoSave);
                TakeSnapshotAsync(state, snapshotKind);
            }
            _context.Logger.Info("SaveHandler",
                "Saved " + title + " in " + watch.Elapsed.TotalSeconds.ToString("0.0") + "s" +
                (syncFailed ? " (sync failed: " + syncError + ")" : string.Empty));
        }

        private void HandleSkip(UIApplication uiApp, DocumentState state, GateResult gate, bool manual)
        {
            string title = ServiceContext.DisplayTitle(state);
            string reason = ServiceContext.DescribeSkip(gate.Skip);
            // Do not re-alert every second: retry the gate after a few minutes.
            _context.Tracker.MarkSkipped(state, DateTime.Now.AddMinutes(5), reason);
            _context.AddActivity(ActivityKind.Skipped, string.Format(Strings.Activity_Skipped, title, reason));
            _context.Logger.Warn("SaveHandler", "Skipped " + title + ": " + reason);

            if (gate.Skip == SkipReason.NeverSaved)
            {
                _context.AddActivity(ActivityKind.Info, string.Format(Strings.Activity_FirstSaveNeeded, title));
                if (manual)
                {
                    TaskDialog.Show(Strings.Error_SaveAsNeededTitle, Strings.Error_SaveAsNeeded);
                    TryPostSaveAs(uiApp);
                }
            }
            else if (gate.Skip == SkipReason.CentralOpenedDirectly && !state.CentralDirectWarned)
            {
                state.CentralDirectWarned = true;
                if (manual || true)
                {
                    TaskDialog.Show(Strings.Error_CentralDirectTitle, Strings.Error_CentralDirect);
                }
            }
            else if (manual && gate.Skip == SkipReason.DiskFull)
            {
                TaskDialog.Show(Strings.Prompt_WarningTitle, Strings.Error_DiskFull);
            }
        }

        private void HandlePostpone(DocumentState state, GateResult gate, EffectiveSettings settings)
        {
            string title = ServiceContext.DisplayTitle(state);
            string reason = ServiceContext.DescribePostpone(gate.Postpone);
            // v1.0.7: retry no faster than every 15s while a command stays
            // active (was every ~6s, flooding the log until the user
            // finished their command).
            DateTime retryAt = DateTime.Now.AddSeconds(Math.Max(15, settings.IdleWaitSeconds));
            bool changed = !string.Equals(state.LastGateMessage, reason, StringComparison.Ordinal);
            _context.Tracker.MarkWaiting(state, retryAt, reason);
            if (changed)
            {
                _context.AddActivity(ActivityKind.Waiting, string.Format(Strings.Activity_Waiting, title, reason));
                _context.Logger.Info("SaveHandler", "Postponed save of " + title + ": " + reason);
            }
        }

        /// <summary>Revit's "Unable to close all open transaction phases!"
        /// InvalidOperationException from Save() while an edit session is
        /// open. Treated as a temporary postpone (v1.0.15).</summary>
        private static bool IsTransactionPhasesError(Exception ex)
        {
            return ex is InvalidOperationException &&
                   ex.Message != null &&
                   ex.Message.IndexOf("transaction phases", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void DoSave(Document doc, DocumentState state)
        {
            string title = SafeTitle(doc);
            _context.Logger.Info("SaveHandler", "Calling Document.Save() for " + title + ".");
            if (state.IsCloud)
            {
                // Cloud models have their own save path (spec: cloud is P2, tested separately).
                doc.SaveCloudModel();
            }
            else
            {
                doc.Save();
            }
            _context.Logger.Info("SaveHandler", "Document.Save() returned for " + title + ".");
        }

        private void DoSync(UIApplication uiApp, Document doc, EffectiveSettings settings)
        {
            if (!doc.IsWorkshared && !doc.IsModelInCloud)
            {
                throw new InvalidOperationException("Document is not workshared.");
            }

            string user = Environment.UserName;
            try { user = uiApp.Application.Username ?? user; }
            catch { }
            string title = SafeTitle(doc);
            string comment = CommentTemplate.Format(settings.SyncCommentTemplate, user, title, DateTime.Now);

            // Fail fast when central is locked instead of blocking Revit:
            // the scheduler retries at SyncRetryMinutes without any dialog.
            TransactWithCentralOptions transact = new TransactWithCentralOptions();
            transact.SetLockCallback(new CentralLockCallback());

            SynchronizeWithCentralOptions sync = new SynchronizeWithCentralOptions();
            sync.Comment = comment;
            sync.SaveLocalAfter = false; // the local copy was just saved by DoSave / saves after sync

            switch (settings.Relinquish)
            {
                case RelinquishChoice.RelinquishEverything:
                    sync.SetRelinquishOptions(new RelinquishOptions(true));
                    break;
                case RelinquishChoice.RelinquishElementsOnly:
                    RelinquishOptions relinquish = new RelinquishOptions(true);
                    relinquish.UserWorksets = false; // keep worksets, relinquish elements
                    sync.SetRelinquishOptions(relinquish);
                    break;
                default:
                    sync.SetRelinquishOptions(new RelinquishOptions(false)); // keep everything (default)
                    break;
            }

            _context.Logger.Info("SaveHandler", "Calling SynchronizeWithCentral for " + title + ".");
            doc.SynchronizeWithCentral(transact, sync);
            _context.Logger.Info("SaveHandler", "SynchronizeWithCentral returned for " + title + ".");
        }

        private void TakeSnapshotAsync(DocumentState state, SnapshotKind kind)
        {
            EffectiveSettings settings = state.Settings;
            string source = SafePath(state.Document);
            string projectFile = string.IsNullOrWhiteSpace(source)
                ? ServiceContext.DisplayTitle(state)
                : Path.GetFileName(source);
            if (state.IsCloud || string.IsNullOrWhiteSpace(source))
            {
                return;
            }
            DocumentState captured = state;
            _context.Snapshots.CopyAfterSaveAsync(source, projectFile, kind, settings)
                .ContinueWith(delegate(System.Threading.Tasks.Task<SnapshotResult> task)
                {
                    try
                    {
                        SnapshotResult result = task.Result;
                        if (result != null && result.Success)
                        {
                            _context.Tracker.MarkSnapshotDone(captured, DateTime.Now);
                            _context.AddActivity(ActivityKind.Snapshot,
                                string.Format(Strings.Activity_Snapshot,
                                    ServiceContext.DisplayTitle(captured),
                                    SnapshotNaming.FormatBytes(result.SizeBytes)));
                            _context.Logger.Info("SnapshotService", "Snapshot saved: " + result.SnapshotPath);
                        }
                        else if (result != null && !result.Skipped)
                        {
                            _context.AddActivity(ActivityKind.Error,
                                string.Format(Strings.Activity_SnapshotFailed,
                                    ServiceContext.DisplayTitle(captured), result.Error ?? string.Empty));
                        }
                    }
                    catch (Exception ex)
                    {
                        _context.Logger.Warn("SnapshotService", "Snapshot continuation failed: " + ex.Message);
                    }
                });
        }

        // ------------------------------------------------------------------
        private void DoFirstRun(DocumentState state)
        {
            Document doc = state.Document;
            if (doc == null) return;
            string path = SafePath(doc);
            string title = SafeTitle(doc);
            ProjectSettingsFile pf = _context.Settings.GetProjectSettings(path, title, true);
            if (pf == null || pf.FirstRunDecided)
            {
                state.FirstRunQueued = false;
                return;
            }

            EffectiveSettings settings = state.Settings ?? _context.GetSettingsFor(doc);
            FirstRunWindow window;
            try
            {
                window = new FirstRunWindow(
                    title,
                    ServiceContext.DescribeModelKind(state.Kind),
                    settings.SaveIntervalMinutes);
            }
            catch (Exception ex)
            {
                // Never leave FirstRunQueued stuck on: a failed prompt must not
                // suppress retries or block later requests.
                state.FirstRunQueued = false;
                _context.Logger.Warn("SaveHandler",
                    "First-run prompt could not be created for " + title + ": " + ex.Message);
                return;
            }

            _context.Logger.Info("SaveHandler",
                "Showing first-run prompt (modeless) for " + title + ".");
            // v1.0.3 freeze fix: MODELESS. A modal ShowDialog here pumped a
            // nested message loop inside the ExternalEvent handler, which
            // could re-enter Revit API calls and freeze Revit 2025. The
            // user's choice is applied on Closed (UI thread, after this
            // handler has returned to Revit).
            window.Closed += delegate
            {
                try
                {
                    ApplyFirstRunChoice(state, doc, path, title, pf, window);
                }
                catch (Exception ex)
                {
                    _context.Logger.Warn("SaveHandler",
                        "First-run choice failed for " + title + ": " + ex.Message);
                }
                finally
                {
                    state.FirstRunQueued = false;
                }
            };
            try
            {
                RevitWindowHelper.SetOwner(window, _context.UiApp);
                window.Show();
            }
            catch (Exception ex)
            {
                state.FirstRunQueued = false;
                _context.Logger.Warn("SaveHandler",
                    "First-run prompt could not be shown for " + title + ": " + ex.Message);
            }
        }

        private void ApplyFirstRunChoice(
            DocumentState state, Document doc, string path, string title,
            ProjectSettingsFile pf, FirstRunWindow window)
        {
            _context.Logger.Info("SaveHandler",
                "First-run choice for " + title + ": started=" + window.WasStarted +
                ", notNow=" + window.WasNotNow + ".");

            if (window.WasStarted)
            {
                if (pf.Values == null) pf.Values = new SettingsLayer();
                pf.Values.AutoSaveEnabled = true;
                pf.FirstRunDecided = true;
                _context.Settings.SaveProjectSettingsFor(path, title, pf);

                // The chosen interval becomes the user default (see SettingsStore layers).
                SettingsLayer user = _context.Settings.User;
                user.SaveIntervalMinutes = window.SelectedIntervalMinutes;
                _context.Settings.SaveUser(user);

                _context.AddActivity(ActivityKind.Info, string.Format(Strings.Activity_ToggledOn, title));
            }
            else if (window.WasNotNow)
            {
                if (pf.Values == null) pf.Values = new SettingsLayer();
                pf.Values.AutoSaveEnabled = false;
                pf.FirstRunDecided = true;
                _context.Settings.SaveProjectSettingsFor(path, title, pf);
                _context.AddActivity(ActivityKind.Info, string.Format(Strings.Activity_ToggledOff, title));
            }
            // Esc / closed without a button: no decision recorded; the prompt
            // may appear next open.

            try { _context.RefreshDocumentSettings(doc); }
            catch { }
        }

        private void DoApplyBackupCount(UIApplication uiApp, DocumentState state, int backupCount, bool confirmed)
        {
            Document doc = state.Document;
            if (doc == null || backupCount <= 0) return;
            string title = ServiceContext.DisplayTitle(state);

            if (state.Kind == ModelKind.Cloud || state.Kind == ModelKind.CloudWorkshared ||
                state.Kind == ModelKind.FamilyDocument || state.Kind == ModelKind.Linked)
            {
                _context.AddActivity(ActivityKind.Skipped,
                    string.Format(Strings.Activity_Skipped, title, ServiceContext.DescribeSkip(SkipReason.CloudSnapshotOnly)));
                return;
            }
            if (state.Kind == ModelKind.CentralLocalCopy || state.Kind == ModelKind.CentralOpenedDirectly)
            {
                TaskDialog.Show(Strings.Error_BackupCountTitle, Strings.Error_BackupCountCentral);
                return;
            }

            // v1.0.16: a MODAL TaskDialog must never be shown inside the
            // ExternalEvent handler (it pumps a nested message loop inside
            // Execute - freeze/crash risk). The user confirms in the
            // Settings window instead; this handler only runs the Save As.
            if (!confirmed)
            {
                _context.Logger.Warn("SaveHandler",
                    "Backup-count change for " + title + " was not confirmed; skipped.");
                _context.AddActivity(ActivityKind.Skipped,
                    string.Format(Strings.Activity_Skipped, title, "backup count change not confirmed"));
                return;
            }

            _context.Tracker.SetSaving(state, true);
            try
            {
                // Snapshot first so this one-off Save As can never lose the current state.
                EffectiveSettings settings = state.Settings ?? _context.GetSettingsFor(doc);
                string source = SafePath(doc);
                if (!string.IsNullOrWhiteSpace(source) && File.Exists(source))
                {
                    _context.Snapshots.CopyAfterSave(source, Path.GetFileName(source), SnapshotKind.ManualSave, settings);
                }

                SaveAsOptions options = new SaveAsOptions();
                options.OverwriteExistingFile = true;
                options.MaximumBackups = backupCount;
                ModelPath modelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(source);
                doc.SaveAs(modelPath, options);

                _context.Tracker.MarkSaved(state, DateTime.Now);
                _context.AddActivity(ActivityKind.Saved,
                    string.Format(Strings.Activity_SavedManual, title, DateTime.Now.ToString("HH:mm")));
                _context.Logger.Info("SaveHandler", "Applied MaximumBackups=" + backupCount + " to " + title);
            }
            catch (Exception ex)
            {
                _context.Logger.Error("SaveHandler", "Applying backup count failed for " + title, ex);
                _context.AddActivity(ActivityKind.Error,
                    string.Format(Strings.Activity_SaveFailed, title, ex.Message));
                TaskDialog.Show(Strings.Prompt_WarningTitle,
                    string.Format(Strings.Activity_SaveFailed, title, ex.Message));
            }
            finally
            {
                _context.Tracker.SetSaving(state, false);
            }
        }

        // ------------------------------------------------------------------
        // v1.0.6: the "Saving..." popup window is no longer shown around
        // saves (see DoSaveOrSync). SavingWindow remains in the codebase
        // unused, in case it is ever reintroduced behind a setting.

        private Document ResolveDocument(UIApplication uiApp, DocumentState state)
        {
            if (state == null || state.Document == null) return null;
            try
            {
                // v1.0.4 CORE FIX: Revit returns DIFFERENT managed Document
                // instances for the same open project depending on where you
                // got them (events vs Application.Documents), so
                // ReferenceEquals almost always fails and every save request
                // (manual AND timer-automatic) was silently dropped. Document
                // overrides Equals/GetHashCode: "Two document instances are
                // considered equal if they represent the same document
                // currently opened in the Revit session."
                foreach (Document open in uiApp.Application.Documents)
                {
                    bool same = false;
                    try { same = open.Equals(state.Document); }
                    catch { }
                    if (same)
                    {
                        return open;
                    }
                }

                // Fallback: same file path (covers any remaining wrapper oddity
                // for saved projects; a path cannot be open twice in Revit).
                if (!string.IsNullOrWhiteSpace(state.PathName))
                {
                    foreach (Document open in uiApp.Application.Documents)
                    {
                        string openPath = SafePath(open);
                        if (!string.IsNullOrWhiteSpace(openPath) &&
                            string.Equals(openPath, state.PathName, StringComparison.OrdinalIgnoreCase))
                        {
                            return open;
                        }
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        private static bool IsModified(Document doc, DocumentState state)
        {
            try { return doc.IsModified; }
            catch { return state != null && state.IsDirty; }
        }

        private void TryPostSaveAs(UIApplication uiApp)
        {
            try
            {
                RevitCommandId commandId = RevitCommandId.LookupCommandId("ID_FILE_SAVEAS");
                if (commandId != null && uiApp.CanPostCommand(commandId))
                {
                    uiApp.PostCommand(commandId);
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Warn("SaveHandler", "Could not post Save As: " + ex.Message);
            }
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

        /// <summary>Give up immediately when central is locked; the scheduler retries later.</summary>
        private class CentralLockCallback : ICentralLockedCallback
        {
            public bool ShouldWaitForLockAvailability()
            {
                return false;
            }

            public bool ShouldRetryAfterLongWait()
            {
                return false;
            }
        }
    }
}
