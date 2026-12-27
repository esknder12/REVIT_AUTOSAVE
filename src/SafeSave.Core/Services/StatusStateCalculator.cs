using System;
using SafeSave.Core.Models;

namespace SafeSave.Core.Services
{
    /// <summary>Inputs for deciding which status the panel shows. Pure data, no Revit types.</summary>
    public class StatusInput
    {
        public bool EnabledForProject { get; set; }
        public bool NeverSaved { get; set; }
        public bool IsSaving { get; set; }
        public bool IsSyncing { get; set; }
        public bool IsWaitingToSave { get; set; }
        public DateTime? SaveFailedAt { get; set; }
        public DateTime? SyncRetryAt { get; set; }
    }

    /// <summary>
    /// Maps tracker state to the six specification states (plus busy/failed variants).
    /// Priority: Off > Saving/Syncing > SaveFailed > SyncFailed window >
    /// NeedsFirstSave > Waiting > Protected.
    /// </summary>
    public static class StatusStateCalculator
    {
        public static ProtectionState Compute(StatusInput input, DateTime now)
        {
            if (input == null)
            {
                return ProtectionState.Off;
            }
            if (!input.EnabledForProject)
            {
                return ProtectionState.Off;
            }
            if (input.IsSaving)
            {
                return ProtectionState.Saving;
            }
            if (input.IsSyncing)
            {
                return ProtectionState.Syncing;
            }
            if (input.SaveFailedAt.HasValue)
            {
                return ProtectionState.SaveFailed;
            }
            if (input.SyncRetryAt.HasValue && input.SyncRetryAt.Value > now)
            {
                return ProtectionState.SyncFailed;
            }
            if (input.NeverSaved)
            {
                return ProtectionState.NeedsFirstSave;
            }
            if (input.IsWaitingToSave)
            {
                return ProtectionState.Waiting;
            }
            return ProtectionState.Protected;
        }
    }
}
