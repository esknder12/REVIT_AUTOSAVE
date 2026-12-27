using System;
using SafeSave.Core.Services;
using Xunit;

namespace SafeSave.Core.Tests
{
    public class DueCalculatorTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 27, 14, 30, 0);

        private static ScheduleInput DirtyInput()
        {
            return new ScheduleInput
            {
                Enabled = true,
                IsDirtySinceSave = true,
                FirstChangeTime = Now.AddMinutes(-4),
                SaveIntervalMinutes = 10,
                SyncIntervalMinutes = 30
            };
        }

        [Fact]
        public void UnchangedModelIsNeverDue()
        {
            ScheduleInput input = DirtyInput();
            input.IsDirtySinceSave = false;
            DueDecision d = DueCalculator.Evaluate(input, Now);
            Assert.False(d.SaveDue);
            Assert.Null(d.NextSaveAt);
        }

        [Fact]
        public void TimerStartsAtFirstChangeAndCountsDown()
        {
            DueDecision d = DueCalculator.Evaluate(DirtyInput(), Now);
            Assert.False(d.SaveDue);
            Assert.Equal(Now.AddMinutes(6), d.NextSaveAt);
            Assert.Equal(TimeSpan.FromMinutes(6), d.SaveCountdown);
        }

        [Fact]
        public void SaveBecomesDueExactlyAtInterval()
        {
            ScheduleInput input = DirtyInput();
            DueDecision d = DueCalculator.Evaluate(input, Now.AddMinutes(6));
            Assert.True(d.SaveDue);
        }

        [Fact]
        public void ManualSaveResetsTimerBecauseDirtyStateClears()
        {
            // After a manual save the tracker reports not-dirty with no first-change,
            // so nothing is due until the next change (acceptance: manual save resets).
            ScheduleInput input = DirtyInput();
            input.IsDirtySinceSave = false;
            input.FirstChangeTime = null;
            input.LastSaveTime = Now;
            Assert.False(DueCalculator.Evaluate(input, Now.AddHours(1)).SaveDue);
        }

        [Fact]
        public void DisabledProjectIsNeverDue()
        {
            ScheduleInput input = DirtyInput();
            input.Enabled = false;
            input.FirstChangeTime = Now.AddHours(-2);
            Assert.False(DueCalculator.Evaluate(input, Now).SaveDue);
        }

        [Fact]
        public void PostponedSaveWaitsForRetryTime()
        {
            ScheduleInput input = DirtyInput();
            input.FirstChangeTime = Now.AddMinutes(-30);
            input.PostponeRetryAt = Now.AddSeconds(5);
            Assert.False(DueCalculator.Evaluate(input, Now).SaveDue);
            Assert.True(DueCalculator.Evaluate(input, Now.AddSeconds(5)).SaveDue);
        }

        [Fact]
        public void SkippedSaveDoesNotRetryEverySecond()
        {
            ScheduleInput input = DirtyInput();
            input.FirstChangeTime = Now.AddMinutes(-30);
            input.PostponeRetryAt = Now.AddMinutes(5);
            Assert.False(DueCalculator.Evaluate(input, Now).SaveDue);
        }

        [Fact]
        public void SyncHasItsOwnIntervalAndJitter()
        {
            ScheduleInput input = DirtyInput();
            input.SyncEnabled = true;
            input.IsWorksharedLocalCopy = true;
            input.LastSyncTime = Now.AddMinutes(-29);
            input.LastSaveTime = Now.AddMinutes(-1);
            input.SyncJitter = TimeSpan.FromSeconds(90);

            // 29 min + 90s jitter < 30 min: not due yet.
            Assert.False(DueCalculator.Evaluate(input, Now).SyncDue);
            // Past 30 min + jitter: due.
            Assert.True(DueCalculator.Evaluate(input, Now.AddMinutes(3)).SyncDue);
        }

        [Fact]
        public void SyncIsOffUntilEnabled()
        {
            ScheduleInput input = DirtyInput();
            input.IsWorksharedLocalCopy = true;
            input.LastSyncTime = Now.AddHours(-5);
            input.LastSaveTime = Now.AddMinutes(-1);
            Assert.False(DueCalculator.Evaluate(input, Now).SyncDue);
        }

        [Fact]
        public void FailedSyncWaitsForRetryTime()
        {
            ScheduleInput input = DirtyInput();
            input.SyncEnabled = true;
            input.IsWorksharedLocalCopy = true;
            input.LastSyncTime = Now.AddHours(-2);
            input.LastSaveTime = Now.AddMinutes(-1);
            input.SyncRetryAt = Now.AddMinutes(5);
            Assert.False(DueCalculator.Evaluate(input, Now).SyncDue);
            Assert.True(DueCalculator.Evaluate(input, Now.AddMinutes(5)).SyncDue);
        }
    }
}
