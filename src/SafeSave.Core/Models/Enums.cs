using System;

namespace SafeSave.Core.Models
{
    /// <summary>What kind of open document this is, as far as saving is concerned.</summary>
    public enum ModelKind
    {
        Local,
        CentralLocalCopy,
        CentralOpenedDirectly,
        Cloud,
        CloudWorkshared,
        Linked,
        FamilyDocument,
        Detached,
        UnsavedNew
    }

    /// <summary>
    /// The six status states from the UI/UX specification, plus Saving/Syncing busy
    /// variants and a distinct SaveFailed state so a failure is never hidden.
    /// </summary>
    public enum ProtectionState
    {
        Off,
        NeedsFirstSave,
        Protected,
        Waiting,
        Saving,
        Syncing,
        SyncFailed,
        SaveFailed
    }

    public enum GateOutcome
    {
        Allow,
        Postpone,
        Skip
    }

    public enum SkipReason
    {
        None,
        NeverSaved,
        ReadOnly,
        Detached,
        Linked,
        FamilyDocument,
        CentralOpenedDirectly,
        DiskFull,
        CloudSnapshotOnly
    }

    public enum PostponeReason
    {
        None,
        EditModeActive,
        TransactionActive,
        CommandOrDialogActive,
        BusyOtherOperation,
        AlreadySaving
    }

    public enum SnapshotKind
    {
        AutoSave,
        ManualSave,
        Sync
    }

    public enum RelinquishChoice
    {
        KeepEverything,
        RelinquishElementsOnly,
        RelinquishEverything
    }

    public enum ActivityKind
    {
        Info,
        Saved,
        Snapshot,
        Sync,
        SyncFailed,
        Skipped,
        Waiting,
        Error,
        Settings,
        Cleanup
    }

    /// <summary>One line in the status panel "Recent activity" list.</summary>
    [Serializable]
    public class ActivityEntry
    {
        public DateTime Time { get; set; }
        public ActivityKind Kind { get; set; }
        public string Message { get; set; }

        public string TimeDisplay
        {
            get { return Time.ToString("HH:mm"); }
        }
    }
}
