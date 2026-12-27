using System;
using System.IO;
using System.Runtime.Serialization;

namespace SafeSave.Core.Models
{
    /// <summary>
    /// Effective (merged, clamped) settings actually used by the engine.
    /// Defaults follow the product specification exactly.
    /// </summary>
    [DataContract]
    public class EffectiveSettings
    {
        public EffectiveSettings()
        {
            AutoSaveEnabled = true;
            SaveIntervalMinutes = 10;
            IdleWaitSeconds = 5;
            ShowCountdown = true;
            ShowStatusPanelAtStartup = true;
            FirstRunPromptEnabled = true;

            SnapshotsEnabled = true;
            SnapshotFolder = string.Empty;
            SnapshotsToKeep = 10;
            SnapshotSizeLimitGB = 10.0;

            SyncEnabled = false;
            SyncIntervalMinutes = 30;
            SyncCommentTemplate = "SafeSave {user} {time}";
            Relinquish = RelinquishChoice.KeepEverything;
            SyncJitterMaxSeconds = 90;
            SyncRetryMinutes = 5;

            MinimumFreeDiskMB = 512;
            MaximumBackups = 3;
            LogFolder = string.Empty;
        }

        [DataMember] public bool AutoSaveEnabled { get; set; }
        [DataMember] public int SaveIntervalMinutes { get; set; }
        [DataMember] public int IdleWaitSeconds { get; set; }
        [DataMember] public bool ShowCountdown { get; set; }
        [DataMember] public bool ShowStatusPanelAtStartup { get; set; }
        [DataMember] public bool FirstRunPromptEnabled { get; set; }

        [DataMember] public bool SnapshotsEnabled { get; set; }
        [DataMember] public string SnapshotFolder { get; set; }
        [DataMember] public int SnapshotsToKeep { get; set; }
        [DataMember] public double SnapshotSizeLimitGB { get; set; }

        [DataMember] public bool SyncEnabled { get; set; }
        [DataMember] public int SyncIntervalMinutes { get; set; }
        [DataMember] public string SyncCommentTemplate { get; set; }
        [DataMember] public RelinquishChoice Relinquish { get; set; }
        [DataMember] public int SyncJitterMaxSeconds { get; set; }
        [DataMember] public int SyncRetryMinutes { get; set; }

        [DataMember] public int MinimumFreeDiskMB { get; set; }
        [DataMember] public int MaximumBackups { get; set; }
        [DataMember] public string LogFolder { get; set; }

        /// <summary>Snapshot folder with the specification default applied.</summary>
        public string ResolvedSnapshotFolder
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(SnapshotFolder))
                {
                    return SnapshotFolder;
                }
                return DefaultSnapshotFolder();
            }
        }

        public string ResolvedLogFolder
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(LogFolder))
                {
                    return LogFolder;
                }
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SafeSave", "Logs");
            }
        }

        public static string DefaultSnapshotFolder()
        {
            // LocalAppData on purpose: outside cloud-synced folders (spec, Recovery snapshots).
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SafeSave", "Snapshots");
        }

        /// <summary>Pull every value into the range the specification allows.</summary>
        public void Clamp()
        {
            SaveIntervalMinutes = ClampInt(SaveIntervalMinutes, 1, 60);
            IdleWaitSeconds = ClampInt(IdleWaitSeconds, 1, 120);
            SnapshotsToKeep = ClampInt(SnapshotsToKeep, 1, 100);
            if (double.IsNaN(SnapshotSizeLimitGB) || SnapshotSizeLimitGB < 0.1)
            {
                SnapshotSizeLimitGB = 0.1;
            }
            if (SnapshotSizeLimitGB > 1024.0)
            {
                SnapshotSizeLimitGB = 1024.0;
            }
            SyncIntervalMinutes = ClampInt(SyncIntervalMinutes, 1, 240);
            SyncJitterMaxSeconds = ClampInt(SyncJitterMaxSeconds, 0, 600);
            SyncRetryMinutes = ClampInt(SyncRetryMinutes, 1, 120);
            MinimumFreeDiskMB = ClampInt(MinimumFreeDiskMB, 0, 1024 * 1024);
            MaximumBackups = ClampInt(MaximumBackups, 0, 20);
            if (string.IsNullOrWhiteSpace(SyncCommentTemplate))
            {
                SyncCommentTemplate = "SafeSave {user} {time}";
            }
        }

        internal static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }

    /// <summary>
    /// One settings layer (company, user or per-project). Every member is nullable /
    /// may be null so that "not set in this layer" is distinguishable from a real value.
    /// Serialised with DataContractJsonSerializer so the same code runs on
    /// .NET Framework 4.8 and on .NET 8/10 with no third-party JSON library.
    /// </summary>
    [DataContract]
    public class SettingsLayer
    {
        [DataMember] public bool? AutoSaveEnabled { get; set; }
        [DataMember] public int? SaveIntervalMinutes { get; set; }
        [DataMember] public int? IdleWaitSeconds { get; set; }
        [DataMember] public bool? ShowCountdown { get; set; }
        [DataMember] public bool? ShowStatusPanelAtStartup { get; set; }
        [DataMember] public bool? FirstRunPromptEnabled { get; set; }

        [DataMember] public bool? SnapshotsEnabled { get; set; }
        [DataMember] public string SnapshotFolder { get; set; }
        [DataMember] public int? SnapshotsToKeep { get; set; }
        [DataMember] public double? SnapshotSizeLimitGB { get; set; }

        [DataMember] public bool? SyncEnabled { get; set; }
        [DataMember] public int? SyncIntervalMinutes { get; set; }
        [DataMember] public string SyncCommentTemplate { get; set; }
        [DataMember] public RelinquishChoice? Relinquish { get; set; }
        [DataMember] public int? SyncJitterMaxSeconds { get; set; }
        [DataMember] public int? SyncRetryMinutes { get; set; }

        [DataMember] public int? MinimumFreeDiskMB { get; set; }
        [DataMember] public int? MaximumBackups { get; set; }
        [DataMember] public string LogFolder { get; set; }

        /// <summary>Build a fully-set layer from effective settings (Settings dialog Save).</summary>
        public static SettingsLayer FromEffective(EffectiveSettings s)
        {
            return new SettingsLayer
            {
                AutoSaveEnabled = s.AutoSaveEnabled,
                SaveIntervalMinutes = s.SaveIntervalMinutes,
                IdleWaitSeconds = s.IdleWaitSeconds,
                ShowCountdown = s.ShowCountdown,
                ShowStatusPanelAtStartup = s.ShowStatusPanelAtStartup,
                FirstRunPromptEnabled = s.FirstRunPromptEnabled,
                SnapshotsEnabled = s.SnapshotsEnabled,
                SnapshotFolder = s.SnapshotFolder,
                SnapshotsToKeep = s.SnapshotsToKeep,
                SnapshotSizeLimitGB = s.SnapshotSizeLimitGB,
                SyncEnabled = s.SyncEnabled,
                SyncIntervalMinutes = s.SyncIntervalMinutes,
                SyncCommentTemplate = s.SyncCommentTemplate,
                Relinquish = s.Relinquish,
                SyncJitterMaxSeconds = s.SyncJitterMaxSeconds,
                SyncRetryMinutes = s.SyncRetryMinutes,
                MinimumFreeDiskMB = s.MinimumFreeDiskMB,
                MaximumBackups = s.MaximumBackups,
                LogFolder = s.LogFolder
            };
        }

        /// <summary>Copy effective values back into this layer (used by the Settings dialog).</summary>
        public void CopyFrom(EffectiveSettings s)
        {
            SettingsLayer from = FromEffective(s);
            AutoSaveEnabled = from.AutoSaveEnabled;
            SaveIntervalMinutes = from.SaveIntervalMinutes;
            IdleWaitSeconds = from.IdleWaitSeconds;
            ShowCountdown = from.ShowCountdown;
            ShowStatusPanelAtStartup = from.ShowStatusPanelAtStartup;
            FirstRunPromptEnabled = from.FirstRunPromptEnabled;
            SnapshotsEnabled = from.SnapshotsEnabled;
            SnapshotFolder = from.SnapshotFolder;
            SnapshotsToKeep = from.SnapshotsToKeep;
            SnapshotSizeLimitGB = from.SnapshotSizeLimitGB;
            SyncEnabled = from.SyncEnabled;
            SyncIntervalMinutes = from.SyncIntervalMinutes;
            SyncCommentTemplate = from.SyncCommentTemplate;
            Relinquish = from.Relinquish;
            SyncJitterMaxSeconds = from.SyncJitterMaxSeconds;
            SyncRetryMinutes = from.SyncRetryMinutes;
            MinimumFreeDiskMB = from.MinimumFreeDiskMB;
            MaximumBackups = from.MaximumBackups;
            LogFolder = from.LogFolder;
        }
    }

    /// <summary>Shape of the BIM-manager deployed company file.</summary>
    [DataContract]
    public class CompanySettingsFile
    {
        /// <summary>When true, company values win over user and project values.</summary>
        [DataMember] public bool Locked { get; set; }

        [DataMember] public SettingsLayer Values { get; set; }
    }

    /// <summary>Shape of a per-project settings file (kept in the user's SafeSave folder).</summary>
    [DataContract]
    public class ProjectSettingsFile
    {
        [DataMember] public string ProjectPath { get; set; }
        [DataMember] public bool FirstRunDecided { get; set; }
        [DataMember] public SettingsLayer Values { get; set; }
    }
}
