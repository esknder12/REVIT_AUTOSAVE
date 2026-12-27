using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SafeSave.Core.Models;

namespace SafeSave.Engine
{
    /// <summary>
    /// The safety rules from the specification, checked on the Revit UI thread
    /// inside the ExternalEvent handler (never from the background timer):
    ///
    ///   Postpone + retry : a command, transaction, edit mode or dialog is active;
    ///                      Revit is already saving/syncing/printing/exporting.
    ///   Skip + tell why  : never saved, read-only, detached-and-unsaved, linked
    ///                      file, family document, central opened directly,
    ///                      or free disk below the configured limit.
    /// </summary>
    public class SafetyGate
    {
        public GateResult Evaluate(Document doc, DocumentState state, EffectiveSettings settings, bool busyOtherOperation)
        {
            if (doc == null || state == null)
            {
                return GateResult.Skipped(SkipReason.NeverSaved);
            }
            if (settings == null)
            {
                settings = new EffectiveSettings();
            }

            // ---- Skip conditions (state classified fresh by the handler) ----
            switch (state.Kind)
            {
                case ModelKind.FamilyDocument:
                    return GateResult.Skipped(SkipReason.FamilyDocument);
                case ModelKind.Linked:
                    return GateResult.Skipped(SkipReason.Linked);
                case ModelKind.UnsavedNew:
                    return GateResult.Skipped(SkipReason.NeverSaved);
                case ModelKind.Detached:
                    return GateResult.Skipped(SkipReason.Detached);
                case ModelKind.CentralOpenedDirectly:
                    return GateResult.Skipped(SkipReason.CentralOpenedDirectly);
            }

            bool readOnly = false;
            try { readOnly = doc.IsReadOnly || doc.IsReadOnlyFile; }
            catch { readOnly = false; }
            if (readOnly)
            {
                return GateResult.Skipped(SkipReason.ReadOnly);
            }

            bool isCloud = state.Kind == ModelKind.Cloud || state.Kind == ModelKind.CloudWorkshared;
            if (!isCloud)
            {
                long? freeMB = DiskSpace.GetFreeMB(SafePath(doc));
                if (freeMB.HasValue && freeMB.Value < settings.MinimumFreeDiskMB)
                {
                    return GateResult.Skipped(SkipReason.DiskFull);
                }
            }

            // ---- Postpone conditions (retry shortly) ----
            if (state.IsSaving || state.IsSyncing)
            {
                return GateResult.Postponed(PostponeReason.AlreadySaving);
            }
            if (busyOtherOperation)
            {
                return GateResult.Postponed(PostponeReason.BusyOtherOperation);
            }

            if (IsInEditMode(doc))
            {
                return GateResult.Postponed(PostponeReason.EditModeActive);
            }

            // v1.0.8 CORE FIX (inverted check): Document.IsModifiable is TRUE
            // only while a transaction is open - a model can only be modified
            // inside a transaction, and at idle (no transaction) IsModifiable
            // is FALSE. Idle/false is exactly when Save() is allowed;
            // Save() actually throws if a transaction is open. So a TRUE here
            // means someone else's transaction is open: wait for it to close.
            // (v1.0.0-1.0.7 had this backwards and postponed forever, so the
            // timer could never save.)
            bool modifiable = false;
            try { modifiable = doc.IsModifiable; }
            catch { modifiable = false; }
            if (modifiable)
            {
                return GateResult.Postponed(PostponeReason.TransactionActive);
            }

            return GateResult.Allow();
        }

        /// <summary>
        /// Edit-mode detection. Revit 2026+ (and 2025.3) expose
        /// Document.IsInEditMode() / GetActiveEditMode(); Revit 2023-2025.0 do not,
        /// so there we fall back to the sketch-view check. Sketch and group editing
        /// must be re-tested carefully on the 2023 build (spec Technical design).
        /// </summary>
        private static bool IsInEditMode(Document doc)
        {
#if REVIT2026_API
            try
            {
                return doc.IsInEditMode();
            }
            catch
            {
                return false;
            }
#else
            try
            {
                // Editing a sketch-based element surfaces a ViewSketch as the active view.
                // (Type-name check: ViewSketch is not exposed in every API version.)
                return doc.ActiveView != null && doc.ActiveView.GetType().Name == "ViewSketch";
            }
            catch
            {
                return false;
            }
#endif
        }

        private static string SafePath(Document doc)
        {
            try { return doc.PathName; }
            catch { return null; }
        }
    }
}
