using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SafeSave.Core.Services
{
    /// <summary>
    /// One file (or backup folder) found by a cleanup scan.
    /// IsCentralModel is stamped by the Revit-side scanner (BasicFileInfo) because
    /// pure name matching cannot tell a central model from a local one.
    /// </summary>
    public class BackupCandidate
    {
        public string FullPath { get; set; }
        public string FileName { get; set; }
        public bool IsBackupFolder { get; set; }
        public int Number { get; set; }
        public DateTime LastWriteTime { get; set; }
        public long SizeBytes { get; set; }
        public bool IsCentralModel { get; set; }

        /// <summary>Grouping key: backups of the same original file stay together.</summary>
        public string GroupKey
        {
            get
            {
                string dir = string.Empty;
                if (!string.IsNullOrEmpty(FullPath))
                {
                    int split = FullPath.LastIndexOfAny(new char[] { '\\', '/' });
                    if (split >= 0)
                    {
                        dir = FullPath.Substring(0, split);
                    }
                }
                string baseName = IsBackupFolder
                    ? BackupMatcher.BackupFolderBaseName(FileName)
                    : BackupMatcher.NumberedBackupBaseName(FileName);
                return (dir + "\\" + (baseName ?? FileName)).ToLowerInvariant();
            }
        }

        public string SizeDisplay
        {
            get { return SnapshotNaming.FormatBytes(SizeBytes); }
        }
    }

    /// <summary>The plan produced before anything is moved to the Recycle Bin.</summary>
    public class CleanupPlan
    {
        public List<BackupCandidate> Recommended { get; set; }
        public List<BackupCandidate> KeptNewest { get; set; }
        public long RecommendedBytes { get; set; }
    }

    /// <summary>
    /// Matches only Revit numbered-backup names:  Name.0001.rvt / Name.0001.rfa
    /// (plus workshared backup folders Name_backup, handled conservatively by the
    /// scanner). Central models and their backup folders are never touched.
    /// </summary>
    public static class BackupMatcher
    {
        private static readonly Regex NumberedBackup = new Regex(
            @"^(?<base>.+)\.(?<num>\d{4})\.(?<ext>rvt|rfa)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static bool IsNumberedBackupFile(string fileName)
        {
            int number;
            return TryParseNumberedBackup(fileName, out number);
        }

        public static bool TryParseNumberedBackup(string fileName, out int number)
        {
            number = 0;
            if (string.IsNullOrEmpty(fileName))
            {
                return false;
            }
            Match m = NumberedBackup.Match(fileName);
            if (!m.Success)
            {
                return false;
            }
            return int.TryParse(m.Groups["num"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
        }

        /// <summary>"Tower-A.0003.rvt" -> "Tower-A.rvt". Null when not a numbered backup.</summary>
        public static string NumberedBackupBaseName(string fileName)
        {
            if (string.IsNullOrEmpty(fileName))
            {
                return null;
            }
            Match m = NumberedBackup.Match(fileName);
            if (!m.Success)
            {
                return null;
            }
            return m.Groups["base"].Value + "." + m.Groups["ext"].Value;
        }

        /// <summary>Workshared backup folders look like "Tower-A_backup".</summary>
        public static bool IsBackupFolderName(string folderName)
        {
            if (string.IsNullOrEmpty(folderName))
            {
                return false;
            }
            return folderName.EndsWith("_backup", StringComparison.OrdinalIgnoreCase)
                   && folderName.Length > "_backup".Length;
        }

        public static string BackupFolderBaseName(string folderName)
        {
            if (!IsBackupFolderName(folderName))
            {
                return folderName;
            }
            return folderName.Substring(0, folderName.Length - "_backup".Length);
        }
    }

    /// <summary>
    /// Turns scan results into a preview plan. The newest backup of every original
    /// file is always kept; central models and anything unrecognised are excluded.
    /// </summary>
    public static class CleanupPlanner
    {
        public static CleanupPlan Plan(IEnumerable<BackupCandidate> candidates)
        {
            CleanupPlan plan = new CleanupPlan
            {
                Recommended = new List<BackupCandidate>(),
                KeptNewest = new List<BackupCandidate>()
            };
            if (candidates == null)
            {
                return plan;
            }

            List<BackupCandidate> usable = candidates
                .Where(c => c != null && !c.IsCentralModel)
                .Where(c => c.IsBackupFolder
                    ? BackupMatcher.IsBackupFolderName(c.FileName)
                    : BackupMatcher.IsNumberedBackupFile(c.FileName))
                .ToList();

            foreach (IGrouping<string, BackupCandidate> group in usable.GroupBy(c => c.GroupKey))
            {
                List<BackupCandidate> ordered = group
                    .OrderByDescending(c => c.LastWriteTime)
                    .ThenByDescending(c => c.Number)
                    .ToList();

                plan.KeptNewest.Add(ordered[0]);
                for (int i = 1; i < ordered.Count; i++)
                {
                    plan.Recommended.Add(ordered[i]);
                }
            }

            plan.Recommended = plan.Recommended
                .OrderByDescending(c => c.LastWriteTime)
                .ToList();
            plan.RecommendedBytes = plan.Recommended.Sum(c => Math.Max(0, c.SizeBytes));
            return plan;
        }
    }
}
