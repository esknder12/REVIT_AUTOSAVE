using System;
using System.Collections.Generic;
using SafeSave.Core.Services;
using Xunit;

namespace SafeSave.Core.Tests
{
    public class CleanupTests
    {
        [Theory]
        [InlineData("Tower-A.0001.rvt", true)]
        [InlineData("Tower-A.0012.rfa", true)]
        [InlineData("Tower-A.RVT", false)]
        [InlineData("Tower-A.rvt", false)]
        [InlineData("Tower-A.0001.rte", false)]
        [InlineData("notes.txt", false)]
        [InlineData("Tower-A.1.rvt", false)]
        public void NumberedBackupMatching(string fileName, bool expected)
        {
            Assert.Equal(expected, BackupMatcher.IsNumberedBackupFile(fileName));
        }

        [Fact]
        public void BaseNameStripsNumber()
        {
            Assert.Equal("Tower-A.rvt", BackupMatcher.NumberedBackupBaseName("Tower-A.0003.rvt"));
            Assert.Null(BackupMatcher.NumberedBackupBaseName("Tower-A.rvt"));
        }

        [Fact]
        public void BackupFoldersAreRecognized()
        {
            Assert.True(BackupMatcher.IsBackupFolderName("Tower-A_backup"));
            Assert.False(BackupMatcher.IsBackupFolderName("Tower-A"));
            Assert.Equal("Tower-A", BackupMatcher.BackupFolderBaseName("Tower-A_backup"));
        }

        private static BackupCandidate File(string path, int number, DateTime when, long size, bool central = false)
        {
            return new BackupCandidate
            {
                FullPath = path,
                FileName = System.IO.Path.GetFileName(path),
                IsBackupFolder = false,
                Number = number,
                LastWriteTime = when,
                SizeBytes = size,
                IsCentralModel = central
            };
        }

        [Fact]
        public void PlannerKeepsNewestBackupOfEachFile()
        {
            DateTime t0 = new DateTime(2026, 12, 20, 10, 0, 0);
            List<BackupCandidate> input = new List<BackupCandidate>
            {
                File(@"C:\Proj\Tower-A.0001.rvt", 1, t0, 100),
                File(@"C:\Proj\Tower-A.0002.rvt", 2, t0.AddDays(1), 100),
                File(@"C:\Proj\Tower-A.0003.rvt", 3, t0.AddDays(2), 100),
                File(@"C:\Proj\Other.0001.rvt", 1, t0, 50)
            };
            CleanupPlan plan = CleanupPlanner.Plan(input);
            Assert.Equal(2, plan.Recommended.Count); // 0001 + 0002 of Tower-A
            Assert.Equal(2, plan.KeptNewest.Count);  // newest Tower-A + only Other backup
            Assert.Equal(200, plan.RecommendedBytes);
        }

        [Fact]
        public void PlannerExcludesCentralModelsAndNonBackups()
        {
            DateTime t0 = DateTime.Now;
            List<BackupCandidate> input = new List<BackupCandidate>
            {
                File(@"C:\Proj\Central.0001.rvt", 1, t0, 100, central: true),
                File(@"C:\Proj\Central.0002.rvt", 2, t0, 100, central: true),
                new BackupCandidate
                {
                    FullPath = @"C:\Proj\Random.txt",
                    FileName = "Random.txt",
                    LastWriteTime = t0,
                    SizeBytes = 10
                }
            };
            CleanupPlan plan = CleanupPlanner.Plan(input);
            Assert.Empty(plan.Recommended);
            Assert.Empty(plan.KeptNewest);
        }

        [Fact]
        public void SameNameInDifferentFoldersAreDifferentGroups()
        {
            DateTime t0 = DateTime.Now;
            List<BackupCandidate> input = new List<BackupCandidate>
            {
                File(@"C:\A\Tower.0001.rvt", 1, t0, 10),
                File(@"C:\B\Tower.0001.rvt", 1, t0, 10)
            };
            CleanupPlan plan = CleanupPlanner.Plan(input);
            Assert.Empty(plan.Recommended); // each folder's only backup is its newest: kept
            Assert.Equal(2, plan.KeptNewest.Count);
        }
    }
}
