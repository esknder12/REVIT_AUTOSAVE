using System;
using System.Collections.Generic;
using SafeSave.Core.Models;
using SafeSave.Core.Services;
using Xunit;

namespace SafeSave.Core.Tests
{
    public class SnapshotTests
    {
        [Fact]
        public void PlainNumberedNameRoundTrips()
        {
            string name = SnapshotNaming.BuildSnapshotFileName("Tower-A.rvt", 1);
            Assert.Equal("Tower-A.0001.rvt", name);

            SnapshotInfo info;
            Assert.True(SnapshotNaming.TryParseSnapshotFileName(name, out info));
            Assert.Equal("Tower-A", info.ProjectName);
            Assert.Equal(1, info.Sequence);
            // No timestamp in the name; engine fills it from file time.
            Assert.Equal(DateTime.MinValue, info.Timestamp);
        }

        [Fact]
        public void SequenceIsFormattedAndKindTokenGone()
        {
            string name = SnapshotNaming.BuildSnapshotFileName("Proj.rvt", 3);
            Assert.Equal("Proj.0003.rvt", name);
            Assert.DoesNotContain("autosave", name);
            Assert.DoesNotContain("manual", name);
        }

        [Fact]
        public void PilotExampleProjectNamePlusSequenceOnly()
        {
            Assert.Equal("XAPARTMENT_271226.0001.rvt",
                SnapshotNaming.BuildSnapshotFileName("XAPARTMENT_271226.rvt", 1));
            Assert.Equal("XAPARTMENT_271226.0002.rvt",
                SnapshotNaming.BuildSnapshotFileName("XAPARTMENT_271226.rvt", 2));
            Assert.Equal("GETENET RETA RES_231026.0003.rvt",
                SnapshotNaming.BuildSnapshotFileName("GETENET RETA RES_231026.rvt", 3));
        }

        [Fact]
        public void TimestampedNumberedNamesStillParse()
        {
            SnapshotInfo info;
            Assert.True(SnapshotNaming.TryParseSnapshotFileName(
                "GETENET RETA RES_231026_20261227_141705.0001.rvt", out info));
            Assert.Equal("GETENET RETA RES_231026", info.ProjectName);
            Assert.Equal(new DateTime(2026, 12, 27, 14, 17, 5), info.Timestamp);
        }

        [Fact]
        public void LegacyKindNamesStillParse()
        {
            SnapshotInfo info;
            Assert.True(SnapshotNaming.TryParseSnapshotFileName(
                "Tower-A_20261227_142530_manual.rvt", out info));
            Assert.Equal("Tower-A", info.ProjectName);
            Assert.Equal(SnapshotKind.ManualSave, info.Kind);
        }

        [Fact]
        public void ProjectNamesAreSanitizedForFolders()
        {
            Assert.Equal("My_Project_", SnapshotNaming.SanitizeProjectName("My:Project?.rvt"));
            Assert.Equal("Project", SnapshotNaming.SanitizeProjectName(""));
            Assert.Equal("Tower-A", SnapshotNaming.SanitizeProjectName("C:\\Models\\Tower-A.rvt"));
        }

        [Fact]
        public void NonSnapshotFilesDoNotParse()
        {
            SnapshotInfo info;
            Assert.False(SnapshotNaming.TryParseSnapshotFileName("Tower-A.rvt", out info));
            // Note: "Tower-A.0001.rvt" is the v1.0.14 plain format and DOES
            // parse - covered by PlainNumberedNameRoundTrips above.
            Assert.False(SnapshotNaming.TryParseSnapshotFileName(null, out info));
        }

        private static SnapshotInfo Snap(string fileName, long bytes, DateTime ts)
        {
            SnapshotInfo info;
            SnapshotNaming.TryParseSnapshotFileName(fileName, out info);
            info.SizeBytes = bytes;
            info.Timestamp = ts;
            return info;
        }

        [Fact]
        public void RetentionKeepsNewestN()
        {
            DateTime t0 = new DateTime(2026, 12, 27, 10, 0, 0);
            List<SnapshotInfo> all = new List<SnapshotInfo>
            {
                Snap("P_20261227_100000_autosave.rvt", 100, t0),
                Snap("P_20261227_110000_autosave.rvt", 100, t0.AddHours(1)),
                Snap("P_20261227_120000_autosave.rvt", 100, t0.AddHours(2)),
                Snap("P_20261227_130000_autosave.rvt", 100, t0.AddHours(3))
            };
            List<SnapshotInfo> delete = RetentionPlanner.SelectForDeletion(all, 2, 0);
            Assert.Equal(2, delete.Count);
            Assert.Contains(delete, s => s.Timestamp == t0);
            Assert.Contains(delete, s => s.Timestamp == t0.AddHours(1));
        }

        [Fact]
        public void SizeLimitDeletesOldestKeptButNeverNewest()
        {
            DateTime t0 = new DateTime(2026, 12, 27, 10, 0, 0);
            List<SnapshotInfo> all = new List<SnapshotInfo>
            {
                Snap("P_20261227_100000_autosave.rvt", 600, t0),
                Snap("P_20261227_110000_autosave.rvt", 600, t0.AddHours(1)),
                Snap("P_20261227_120000_autosave.rvt", 600, t0.AddHours(2))
            };
            // Limit 1000 with keep 10: total 1800 -> delete oldest two, keep newest.
            List<SnapshotInfo> delete = RetentionPlanner.SelectForDeletion(all, 10, 1000);
            Assert.Equal(2, delete.Count);
            Assert.DoesNotContain(delete, s => s.Timestamp == t0.AddHours(2));

            // Even a limit smaller than the newest file keeps the newest.
            List<SnapshotInfo> deleteAll = RetentionPlanner.SelectForDeletion(all, 10, 1);
            Assert.Equal(2, deleteAll.Count);
            Assert.DoesNotContain(deleteAll, s => s.Timestamp == t0.AddHours(2));
        }

        [Theory]
        [InlineData(0, "0 B")]
        [InlineData(512, "512 B")]
        [InlineData(1024, "1.0 KB")]
        [InlineData(1536, "1.5 KB")]
        [InlineData(1048576, "1.0 MB")]
        public void FormatBytes(long bytes, string expected)
        {
            Assert.Equal(expected, SnapshotNaming.FormatBytes(bytes));
        }
    }
}
