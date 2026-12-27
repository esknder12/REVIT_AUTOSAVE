using SafeSave.Core.Models;
using SafeSave.Core.Services;
using Xunit;

namespace SafeSave.Core.Tests
{
    public class SettingsMergerTests
    {
        [Fact]
        public void DefaultsMatchSpecification()
        {
            EffectiveSettings s = SettingsMerger.Merge(null, false, null, null);
            Assert.True(s.AutoSaveEnabled);
            Assert.Equal(10, s.SaveIntervalMinutes);
            Assert.Equal(5, s.IdleWaitSeconds);
            Assert.True(s.ShowCountdown);
            Assert.True(s.SnapshotsEnabled);
            Assert.Equal(10, s.SnapshotsToKeep);
            Assert.Equal(10.0, s.SnapshotSizeLimitGB);
            Assert.False(s.SyncEnabled);
            Assert.Equal(30, s.SyncIntervalMinutes);
            Assert.Equal(RelinquishChoice.KeepEverything, s.Relinquish);
        }

        [Fact]
        public void ValuesAreClampedToSpecificationRanges()
        {
            SettingsLayer user = new SettingsLayer
            {
                SaveIntervalMinutes = 999,
                IdleWaitSeconds = 0,
                SnapshotsToKeep = 0,
                SyncIntervalMinutes = 9999
            };
            EffectiveSettings s = SettingsMerger.Merge(null, false, user, null);
            Assert.Equal(60, s.SaveIntervalMinutes);
            Assert.Equal(1, s.IdleWaitSeconds);
            Assert.Equal(1, s.SnapshotsToKeep);
            Assert.Equal(240, s.SyncIntervalMinutes);
        }

        [Fact]
        public void ProjectLayerTurnsOneProjectOffWithoutAffectingOthers()
        {
            SettingsLayer project = new SettingsLayer { AutoSaveEnabled = false };
            EffectiveSettings s = SettingsMerger.Merge(null, false, new SettingsLayer(), project);
            Assert.False(s.AutoSaveEnabled);
        }

        [Fact]
        public void UnlockedPrecedenceIsProjectThenUserThenCompany()
        {
            SettingsLayer company = new SettingsLayer { SaveIntervalMinutes = 5 };
            SettingsLayer user = new SettingsLayer { SaveIntervalMinutes = 15 };
            SettingsLayer project = new SettingsLayer { SaveIntervalMinutes = 20 };

            Assert.Equal(20, SettingsMerger.Merge(company, false, user, project).SaveIntervalMinutes);
            Assert.Equal(15, SettingsMerger.Merge(company, false, user, null).SaveIntervalMinutes);
            Assert.Equal(5, SettingsMerger.Merge(company, false, null, null).SaveIntervalMinutes);
        }

        [Fact]
        public void LockedCompanyWinsOverUserAndProject()
        {
            SettingsLayer company = new SettingsLayer { SaveIntervalMinutes = 5, ShowCountdown = false };
            SettingsLayer user = new SettingsLayer { SaveIntervalMinutes = 15, ShowCountdown = true };
            SettingsLayer project = new SettingsLayer { SaveIntervalMinutes = 20 };

            EffectiveSettings s = SettingsMerger.Merge(company, true, user, project);
            Assert.Equal(5, s.SaveIntervalMinutes);
            Assert.False(s.ShowCountdown);
            // Unset locked keys still fall through to user/project.
            Assert.Equal(10, s.SnapshotsToKeep);
        }
    }
}
