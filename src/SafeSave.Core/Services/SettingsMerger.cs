using SafeSave.Core.Models;

namespace SafeSave.Core.Services
{
    /// <summary>
    /// Merges company / user / project settings layers into one effective set.
    ///
    /// Priority when the company file is unlocked:  project &gt; user &gt; company &gt; defaults.
    /// When the company file is locked (BIM-manager deployed), every value the company
    /// file sets wins over user and project values; unset keys still fall through.
    /// </summary>
    public static class SettingsMerger
    {
        public static EffectiveSettings Merge(
            SettingsLayer company,
            bool companyLocked,
            SettingsLayer user,
            SettingsLayer project)
        {
            EffectiveSettings d = new EffectiveSettings();
            if (company == null) company = new SettingsLayer();
            if (user == null) user = new SettingsLayer();
            if (project == null) project = new SettingsLayer();

            EffectiveSettings r = new EffectiveSettings
            {
                AutoSaveEnabled = Pick(company.AutoSaveEnabled, user.AutoSaveEnabled, project.AutoSaveEnabled, d.AutoSaveEnabled, companyLocked),
                SaveIntervalMinutes = Pick(company.SaveIntervalMinutes, user.SaveIntervalMinutes, project.SaveIntervalMinutes, d.SaveIntervalMinutes, companyLocked),
                IdleWaitSeconds = Pick(company.IdleWaitSeconds, user.IdleWaitSeconds, project.IdleWaitSeconds, d.IdleWaitSeconds, companyLocked),
                ShowCountdown = Pick(company.ShowCountdown, user.ShowCountdown, project.ShowCountdown, d.ShowCountdown, companyLocked),
                ShowStatusPanelAtStartup = Pick(company.ShowStatusPanelAtStartup, user.ShowStatusPanelAtStartup, project.ShowStatusPanelAtStartup, d.ShowStatusPanelAtStartup, companyLocked),
                FirstRunPromptEnabled = Pick(company.FirstRunPromptEnabled, user.FirstRunPromptEnabled, project.FirstRunPromptEnabled, d.FirstRunPromptEnabled, companyLocked),

                SnapshotsEnabled = Pick(company.SnapshotsEnabled, user.SnapshotsEnabled, project.SnapshotsEnabled, d.SnapshotsEnabled, companyLocked),
                SnapshotFolder = Pick(company.SnapshotFolder, user.SnapshotFolder, project.SnapshotFolder, d.SnapshotFolder, companyLocked),
                SnapshotsToKeep = Pick(company.SnapshotsToKeep, user.SnapshotsToKeep, project.SnapshotsToKeep, d.SnapshotsToKeep, companyLocked),
                SnapshotSizeLimitGB = Pick(company.SnapshotSizeLimitGB, user.SnapshotSizeLimitGB, project.SnapshotSizeLimitGB, d.SnapshotSizeLimitGB, companyLocked),

                SyncEnabled = Pick(company.SyncEnabled, user.SyncEnabled, project.SyncEnabled, d.SyncEnabled, companyLocked),
                SyncIntervalMinutes = Pick(company.SyncIntervalMinutes, user.SyncIntervalMinutes, project.SyncIntervalMinutes, d.SyncIntervalMinutes, companyLocked),
                SyncCommentTemplate = Pick(company.SyncCommentTemplate, user.SyncCommentTemplate, project.SyncCommentTemplate, d.SyncCommentTemplate, companyLocked),
                Relinquish = Pick(company.Relinquish, user.Relinquish, project.Relinquish, d.Relinquish, companyLocked),
                SyncJitterMaxSeconds = Pick(company.SyncJitterMaxSeconds, user.SyncJitterMaxSeconds, project.SyncJitterMaxSeconds, d.SyncJitterMaxSeconds, companyLocked),
                SyncRetryMinutes = Pick(company.SyncRetryMinutes, user.SyncRetryMinutes, project.SyncRetryMinutes, d.SyncRetryMinutes, companyLocked),

                MinimumFreeDiskMB = Pick(company.MinimumFreeDiskMB, user.MinimumFreeDiskMB, project.MinimumFreeDiskMB, d.MinimumFreeDiskMB, companyLocked),
                MaximumBackups = Pick(company.MaximumBackups, user.MaximumBackups, project.MaximumBackups, d.MaximumBackups, companyLocked),
                LogFolder = Pick(company.LogFolder, user.LogFolder, project.LogFolder, d.LogFolder, companyLocked)
            };

            r.Clamp();
            return r;
        }

        private static T Pick<T>(T? company, T? user, T? project, T fallback, bool companyLocked)
            where T : struct
        {
            if (companyLocked)
            {
                if (company.HasValue) return company.Value;
                if (project.HasValue) return project.Value;
                if (user.HasValue) return user.Value;
                return fallback;
            }
            if (project.HasValue) return project.Value;
            if (user.HasValue) return user.Value;
            if (company.HasValue) return company.Value;
            return fallback;
        }

        private static string Pick(string company, string user, string project, string fallback, bool companyLocked)
        {
            if (companyLocked)
            {
                if (!string.IsNullOrWhiteSpace(company)) return company;
                if (!string.IsNullOrWhiteSpace(project)) return project;
                if (!string.IsNullOrWhiteSpace(user)) return user;
                return fallback;
            }
            if (!string.IsNullOrWhiteSpace(project)) return project;
            if (!string.IsNullOrWhiteSpace(user)) return user;
            if (!string.IsNullOrWhiteSpace(company)) return company;
            return fallback;
        }
    }
}
