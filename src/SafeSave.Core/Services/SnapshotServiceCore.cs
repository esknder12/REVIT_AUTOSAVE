using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using SafeSave.Core.Models;

namespace SafeSave.Core.Services
{
    /// <summary>Metadata for one snapshot file on disk.</summary>
    public class SnapshotInfo
    {
        public string FullPath { get; set; }
        public string FileName { get; set; }
        public string ProjectName { get; set; }
        public DateTime Timestamp { get; set; }
        public SnapshotKind Kind { get; set; }

        /// <summary>Sequence from a plain numbered name (v1.0.14:
        /// Project.0002.rvt -> 2). 0 for legacy timestamped names.</summary>
        public int Sequence { get; set; }

        public long SizeBytes { get; set; }

        public string SizeDisplay
        {
            get { return SnapshotNaming.FormatBytes(SizeBytes); }
        }

        public string DateDisplay
        {
            get { return Timestamp.ToString("yyyy-MM-dd HH:mm"); }
        }
    }

    /// <summary>
    /// Snapshot file naming (v1.0.14, pilot request): beside the project
    /// file, project name + sequence ONLY - e.g. XAPARTMENT_271226.0001.rvt,
    /// .0002, .0003 (no date, time or other text). The v1.0.12 format
    /// Tower-A_20261227_142530.0001.rvt and the pre-v1.0.12 format
    /// Tower-A_20261227_142530_autosave.rvt still parse so older
    /// snapshots remain restorable.
    /// </summary>
    public static class SnapshotNaming
    {
        private static readonly Regex Pattern = new Regex(
            @"^(?<project>.+)_(?<date>\d{8})_(?<time>\d{6})_(?<kind>autosave|manual|sync)(?<ext>\.[^.]+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // v1.0.12 format: Project_yyyyMMdd_HHmmss.NNNN.rvt (Revit-style sequence).
        private static readonly Regex NumberedPattern = new Regex(
            @"^(?<project>.+)_(?<date>\d{8})_(?<time>\d{6})\.(?<seq>\d{4})(?<ext>\.[^.]+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // v1.0.14 format: Project.NNNN.rvt (project name + sequence only).
        // Tried AFTER NumberedPattern so v1.0.12 timestamped names keep
        // their parsed project/timestamp.
        private static readonly Regex PlainNumberedPattern = new Regex(
            @"^(?<project>.+)\.(?<seq>\d{4,})(?<ext>\.[^.]+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static string SanitizeProjectName(string projectFileName)
        {
            // Normalise separators first so behaviour does not depend on the OS path rules.
            string raw = (projectFileName ?? string.Empty).Replace('\\', '/');
            string name = Path.GetFileNameWithoutExtension(raw);
            if (string.IsNullOrWhiteSpace(name))
            {
                name = "Project";
            }
            StringBuilder sb = new StringBuilder();
            foreach (char c in name)
            {
                if (c < 32 || c == '\\' || c == '/' || c == ':' || c == '*' || c == '?' ||
                    c == '"' || c == '<' || c == '>' || c == '|')
                {
                    sb.Append('_');
                }
                else
                {
                    sb.Append(c);
                }
            }
            string cleaned = sb.ToString().Trim(' ', '.');
            return cleaned.Length == 0 ? "Project" : cleaned;
        }

        /// <summary>Snapshot name: project name + sequence only, e.g.
        /// XAPARTMENT_271226.0001.rvt (v1.0.14 pilot request).</summary>
        public static string BuildSnapshotFileName(string projectFileName, int sequence)
        {
            string ext = Path.GetExtension(projectFileName ?? string.Empty);
            if (string.IsNullOrWhiteSpace(ext))
            {
                ext = ".rvt";
            }
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}.{1:D4}{2}",
                SanitizeProjectName(projectFileName),
                Math.Max(1, sequence),
                ext.ToLowerInvariant());
        }

        public static bool TryParseSnapshotFileName(string fileName, out SnapshotInfo info)
        {
            info = null;
            if (string.IsNullOrEmpty(fileName))
            {
                return false;
            }
            Match m = NumberedPattern.Match(fileName);
            bool numbered = m.Success;
            bool plain = false;
            if (!numbered)
            {
                m = PlainNumberedPattern.Match(fileName);
                plain = m.Success;
                if (!plain)
                {
                    m = Pattern.Match(fileName);
                    if (!m.Success)
                    {
                        return false;
                    }
                }
            }
            DateTime ts = DateTime.MinValue;
            int sequence = 0;
            if (plain)
            {
                // No timestamp in the name: the engine layer fills
                // Timestamp from the file's last-write time.
                if (!int.TryParse(m.Groups["seq"].Value, out sequence))
                {
                    return false;
                }
            }
            else if (!DateTime.TryParseExact(
                    m.Groups["date"].Value + m.Groups["time"].Value,
                    "yyyyMMddHHmmss",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out ts))
            {
                return false;
            }
            SnapshotKind kind = SnapshotKind.AutoSave;
            if (!numbered && !plain)
            {
                string token = m.Groups["kind"].Value.ToLowerInvariant();
                if (token == "manual") kind = SnapshotKind.ManualSave;
                else if (token == "sync") kind = SnapshotKind.Sync;
            }

            info = new SnapshotInfo
            {
                FileName = fileName,
                ProjectName = m.Groups["project"].Value,
                Timestamp = ts,
                Kind = kind,
                Sequence = sequence
            };
            return true;
        }

        public static string FormatBytes(long bytes)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double value = bytes;
            int unit = 0;
            while (value >= 1024.0 && unit < units.Length - 1)
            {
                value /= 1024.0;
                unit++;
            }
            if (unit == 0)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0} {1}", bytes, units[unit]);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0:0.0} {1}", value, units[unit]);
        }
    }

    /// <summary>
    /// Retention: keep the newest N snapshots and stay under the total size limit.
    /// The single newest snapshot is never deleted, whatever the limits say.
    /// </summary>
    public static class RetentionPlanner
    {
        public static List<SnapshotInfo> SelectForDeletion(
            IEnumerable<SnapshotInfo> snapshots,
            int keepCount,
            long sizeLimitBytes)
        {
            List<SnapshotInfo> result = new List<SnapshotInfo>();
            if (snapshots == null)
            {
                return result;
            }

            List<SnapshotInfo> ordered = snapshots
                .Where(s => s != null)
                .OrderByDescending(s => s.Timestamp)
                .ThenByDescending(s => s.FileName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (ordered.Count == 0)
            {
                return result;
            }

            int keep = Math.Max(1, keepCount);
            List<SnapshotInfo> kept = new List<SnapshotInfo>();
            List<SnapshotInfo> overflow = new List<SnapshotInfo>();

            foreach (SnapshotInfo s in ordered)
            {
                if (kept.Count < keep)
                {
                    kept.Add(s);
                }
                else
                {
                    overflow.Add(s);
                }
            }

            if (sizeLimitBytes > 0)
            {
                long total = kept.Sum(s => Math.Max(0, s.SizeBytes));
                // Delete oldest kept snapshots until under the limit, but never the newest.
                for (int i = kept.Count - 1; i >= 1 && total > sizeLimitBytes; i--)
                {
                    overflow.Add(kept[i]);
                    total -= Math.Max(0, kept[i].SizeBytes);
                    kept.RemoveAt(i);
                }
            }

            result.AddRange(overflow);
            return result;
        }
    }
}
