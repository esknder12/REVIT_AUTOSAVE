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
    /// Snapshot file naming:  Tower-A_20261227_142530_autosave.rvt
    /// The kind token makes the Restore window's Type column possible without a database.
    /// </summary>
    public static class SnapshotNaming
    {
        private static readonly Regex Pattern = new Regex(
            @"^(?<project>.+)_(?<date>\d{8})_(?<time>\d{6})_(?<kind>autosave|manual|sync)(?<ext>\.[^.]+)$",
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

        public static string BuildSnapshotFileName(string projectFileName, DateTime timestamp, SnapshotKind kind)
        {
            string ext = Path.GetExtension(projectFileName ?? string.Empty);
            if (string.IsNullOrWhiteSpace(ext))
            {
                ext = ".rvt";
            }
            string token;
            switch (kind)
            {
                case SnapshotKind.ManualSave:
                    token = "manual";
                    break;
                case SnapshotKind.Sync:
                    token = "sync";
                    break;
                default:
                    token = "autosave";
                    break;
            }
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}_{1}_{2}_{3}{4}",
                SanitizeProjectName(projectFileName),
                timestamp.ToString("yyyyMMdd"),
                timestamp.ToString("HHmmss"),
                token,
                ext.ToLowerInvariant());
        }

        public static bool TryParseSnapshotFileName(string fileName, out SnapshotInfo info)
        {
            info = null;
            if (string.IsNullOrEmpty(fileName))
            {
                return false;
            }
            Match m = Pattern.Match(fileName);
            if (!m.Success)
            {
                return false;
            }
            DateTime ts;
            if (!DateTime.TryParseExact(
                    m.Groups["date"].Value + m.Groups["time"].Value,
                    "yyyyMMddHHmmss",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out ts))
            {
                return false;
            }
            SnapshotKind kind = SnapshotKind.AutoSave;
            string token = m.Groups["kind"].Value.ToLowerInvariant();
            if (token == "manual") kind = SnapshotKind.ManualSave;
            else if (token == "sync") kind = SnapshotKind.Sync;

            info = new SnapshotInfo
            {
                FileName = fileName,
                ProjectName = m.Groups["project"].Value,
                Timestamp = ts,
                Kind = kind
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
