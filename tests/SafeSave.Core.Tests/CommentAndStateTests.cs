using System;
using SafeSave.Core.Models;
using SafeSave.Core.Services;
using Xunit;

namespace SafeSave.Core.Tests
{
    public class CommentAndStateTests
    {
        [Fact]
        public void CommentTemplateExpandsKnownTokens()
        {
            DateTime now = new DateTime(2026, 12, 27, 14, 40, 0);
            string text = CommentTemplate.Format("SafeSave {user} {time} {project}", "eskinder", "Tower-A", now);
            Assert.Equal("SafeSave eskinder 14:40 Tower-A", text);
        }

        [Fact]
        public void UnknownTokensAreLeftAloneAndEmptyFallsBackToDefault()
        {
            DateTime now = new DateTime(2026, 12, 27, 14, 40, 0);
            Assert.Equal("SafeSave eskinder 14:40", CommentTemplate.Format("", "eskinder", "P", now));
            Assert.Equal("Hi {unknown}", CommentTemplate.Format("Hi {unknown}", "eskinder", "P", now));
        }

        private static StatusInput BaseInput()
        {
            return new StatusInput { EnabledForProject = true };
        }

        [Fact]
        public void OffWinsOverEverything()
        {
            StatusInput input = BaseInput();
            input.EnabledForProject = false;
            input.IsSaving = true;
            Assert.Equal(ProtectionState.Off, StatusStateCalculator.Compute(input, DateTime.Now));
        }

        [Fact]
        public void SavingBeatsNeedsFirstSave()
        {
            StatusInput input = BaseInput();
            input.NeverSaved = true;
            input.IsSaving = true;
            Assert.Equal(ProtectionState.Saving, StatusStateCalculator.Compute(input, DateTime.Now));
        }

        [Fact]
        public void SyncFailedOnlyInsideRetryWindow()
        {
            DateTime now = DateTime.Now;
            StatusInput input = BaseInput();
            input.SyncRetryAt = now.AddMinutes(5);
            Assert.Equal(ProtectionState.SyncFailed, StatusStateCalculator.Compute(input, now));

            input.SyncRetryAt = now.AddMinutes(-1);
            Assert.Equal(ProtectionState.Protected, StatusStateCalculator.Compute(input, now));
        }

        [Fact]
        public void WaitingAndProtected()
        {
            StatusInput input = BaseInput();
            input.IsWaitingToSave = true;
            Assert.Equal(ProtectionState.Waiting, StatusStateCalculator.Compute(input, DateTime.Now));

            input.IsWaitingToSave = false;
            Assert.Equal(ProtectionState.Protected, StatusStateCalculator.Compute(input, DateTime.Now));
        }

        [Fact]
        public void PathsCompareAcrossSlashStyleAndCase()
        {
            Assert.True(PathComparison.PathsEqual(@"C:\Proj\Tower-A.rvt", "c:/proj/tower-a.rvt"));
            Assert.True(PathComparison.PathsEqual(
                @"C:\Projects\Tower-A.rvt", @"\\server\share\Projects\Tower-A.rvt"));
            Assert.False(PathComparison.PathsEqual(
                @"C:\Projects\Tower-A.rvt", @"C:\Other\Tower-A.rvt"));
        }
    }
}
