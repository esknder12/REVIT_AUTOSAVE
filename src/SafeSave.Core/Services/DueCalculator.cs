using System;

namespace SafeSave.Core.Services
{
    /// <summary>A point-in-time copy of one document's scheduling state (no Revit types).</summary>
    public class ScheduleInput
    {
        public bool Enabled { get; set; }
        public bool IsDirtySinceSave { get; set; }
        public DateTime? FirstChangeTime { get; set; }
        public DateTime? LastSaveTime { get; set; }
        public DateTime? LastSyncTime { get; set; }
        public bool SyncEnabled { get; set; }
        public bool IsWorksharedLocalCopy { get; set; }
        public int SaveIntervalMinutes { get; set; }
        public int SyncIntervalMinutes { get; set; }
        public TimeSpan SyncJitter { get; set; }
        public DateTime? PostponeRetryAt { get; set; }
        public DateTime? SyncRetryAt { get; set; }
        public bool IsSaving { get; set; }
    }

    /// <summary>What the scheduler should do with a document right now.</summary>
    public class DueDecision
    {
        public bool SaveDue { get; set; }
        public bool SyncDue { get; set; }
        public DateTime? NextSaveAt { get; set; }
        public DateTime? NextSyncAt { get; set; }
        public TimeSpan? SaveCountdown { get; set; }
        public TimeSpan? SyncCountdown { get; set; }
    }

    /// <summary>
    /// Pure scheduling rules from the specification:
    ///  - the save timer starts at the first change after the last save;
    ///  - an unchanged model is never due;
    ///  - sync has its own interval and only runs for a local copy of a central model;
    ///  - a postponed save retries at PostponeRetryAt, a failed sync at SyncRetryAt.
    /// </summary>
    public static class DueCalculator
    {
        public static DueDecision Evaluate(ScheduleInput input, DateTime now)
        {
            DueDecision result = new DueDecision();
            if (input == null)
            {
                return result;
            }

            // ---- Save ----------------------------------------------------
            if (input.Enabled && input.IsDirtySinceSave && input.FirstChangeTime.HasValue)
            {
                DateTime dueAt = input.FirstChangeTime.Value.AddMinutes(Math.Max(1, input.SaveIntervalMinutes));
                result.NextSaveAt = dueAt;
                TimeSpan remaining = dueAt - now;
                result.SaveCountdown = remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;

                bool retryWindowOpen = !input.PostponeRetryAt.HasValue || now >= input.PostponeRetryAt.Value;
                result.SaveDue = !input.IsSaving && now >= dueAt && retryWindowOpen;
            }

            // ---- Sync ----------------------------------------------------
            if (input.Enabled && input.SyncEnabled && input.IsWorksharedLocalCopy)
            {
                DateTime? anchor = null;
                if (input.LastSyncTime.HasValue)
                {
                    anchor = input.LastSyncTime.Value;
                }
                else if (input.LastSaveTime.HasValue)
                {
                    anchor = input.LastSaveTime.Value;
                }
                else if (input.FirstChangeTime.HasValue)
                {
                    anchor = input.FirstChangeTime.Value;
                }

                if (anchor.HasValue)
                {
                    DateTime dueAt = anchor.Value
                        .AddMinutes(Math.Max(1, input.SyncIntervalMinutes))
                        .Add(input.SyncJitter);

                    // Don't sync a model with nothing new since the last sync.
                    bool hasUnsyncedWork =
                        input.IsDirtySinceSave ||
                        (input.LastSaveTime.HasValue &&
                         (!input.LastSyncTime.HasValue || input.LastSaveTime.Value > input.LastSyncTime.Value));

                    if (hasUnsyncedWork)
                    {
                        result.NextSyncAt = dueAt;
                        TimeSpan remaining = dueAt - now;
                        result.SyncCountdown = remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;

                        bool retryWindowOpen = !input.SyncRetryAt.HasValue || now >= input.SyncRetryAt.Value;
                        // A due save goes first; the handler chains sync after it.
                        result.SyncDue = !input.IsSaving && now >= dueAt && retryWindowOpen;
                    }
                }
            }

            return result;
        }
    }
}
