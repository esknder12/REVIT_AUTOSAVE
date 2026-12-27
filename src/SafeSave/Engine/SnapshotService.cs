using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SafeSave.Core.Models;
using SafeSave.Core.Services;

namespace SafeSave.Engine
{
    public class SnapshotResult
    {
        public bool Success { get; set; }
        public bool Skipped { get; set; }
        public string SnapshotPath { get; set; }
        public string Error { get; set; }
        public long SizeBytes { get; set; }
    }

    /// <summary>
    /// Recovery snapshots (spec: SnapshotService). After a successful save the
    /// saved file is copied to  &lt;SnapshotFolder&gt;\&lt;Project&gt;\&lt;Project&gt;_yyyyMMdd_HHmmss_&lt;kind&gt;.rvt
    /// in the background, verified by file size, then pruned to the retention
    /// limits (last N, total size). The active model's path is never touched.
    /// Snapshots cover file-based models only; cloud models rely on cloud history.
    /// </summary>
    public class SnapshotService
    {
        private readonly Logger _logger;

        public SnapshotService(Logger logger)
        {
            _logger = logger;
        }

        public string ProjectFolderName(string projectFileName)
        {
            return SnapshotNaming.SanitizeProjectName(projectFileName);
        }

        public string GetProjectFolder(string rootFolder, string projectFileName)
        {
            return Path.Combine(rootFolder, ProjectFolderName(projectFileName));
        }

        /// <summary>
        /// Snapshot root for a project file (v1.0.9, pilot request): when the
        /// user has not set a custom snapshot folder, snapshots live beside
        /// the project file in a "SafeSave Backups" subfolder of the project
        /// folder - the same location family as Revit's own numbered backups
        /// (*.001.rvt) - instead of the hidden LocalAppData default. A custom
        /// SnapshotFolder setting always wins (single shared root).
        /// </summary>
        public string GetSnapshotRoot(string sourcePath, EffectiveSettings settings)
        {
            if (settings != null && !string.IsNullOrWhiteSpace(settings.SnapshotFolder))
            {
                return settings.SnapshotFolder;
            }
            string dir = string.IsNullOrWhiteSpace(sourcePath) ? null : Path.GetDirectoryName(sourcePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                return Path.Combine(dir, "SafeSave Backups");
            }
            return settings != null ? settings.ResolvedSnapshotFolder : EffectiveSettings.DefaultSnapshotFolder();
        }

        public Task<SnapshotResult> CopyAfterSaveAsync(
            string sourcePath, string projectFileName, SnapshotKind kind, EffectiveSettings settings)
        {
            return Task.Run(() => CopyAfterSave(sourcePath, projectFileName, kind, settings));
        }

        public SnapshotResult CopyAfterSave(
            string sourcePath, string projectFileName, SnapshotKind kind, EffectiveSettings settings)
        {
            SnapshotResult result = new SnapshotResult();
            try
            {
                if (settings == null || !settings.SnapshotsEnabled)
                {
                    result.Skipped = true;
                    return result;
                }
                if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
                {
                    // Cloud models have no local file to copy.
                    result.Skipped = true;
                    return result;
                }

                string folder = GetProjectFolder(GetSnapshotRoot(sourcePath, settings), projectFileName);
                Directory.CreateDirectory(folder);

                string fileName = SnapshotNaming.BuildSnapshotFileName(projectFileName, DateTime.Now, kind);
                string dest = Path.Combine(folder, fileName);
                int suffix = 1;
                while (File.Exists(dest))
                {
                    dest = Path.Combine(folder, Path.GetFileNameWithoutExtension(fileName) + "_" + suffix +
                        Path.GetExtension(fileName));
                    suffix++;
                }

                long sourceLength = new FileInfo(sourcePath).Length;
                File.Copy(sourcePath, dest, false);

                long copiedLength = new FileInfo(dest).Length;
                if (copiedLength != sourceLength)
                {
                    TryDelete(dest);
                    result.Error = "Copied size " + copiedLength + " does not match source size " + sourceLength + ".";
                    return result;
                }

                result.Success = true;
                result.SnapshotPath = dest;
                result.SizeBytes = copiedLength;

                Prune(folder, settings);
                return result;
            }
            catch (Exception ex)
            {
                result.Error = ex.Message;
                _logger.Error("SnapshotService", "Snapshot copy failed for " + sourcePath, ex);
                return result;
            }
        }

        /// <summary>Delete oldest snapshots beyond the count/size limits. Never deletes the newest.</summary>
        public void Prune(string projectFolder, EffectiveSettings settings)
        {
            try
            {
                List<SnapshotInfo> snapshots = ListSnapshotsInFolder(projectFolder);
                long limitBytes = (long)(settings.SnapshotSizeLimitGB * 1024.0 * 1024.0 * 1024.0);
                List<SnapshotInfo> toDelete = RetentionPlanner.SelectForDeletion(
                    snapshots, settings.SnapshotsToKeep, limitBytes);
                foreach (SnapshotInfo info in toDelete)
                {
                    TryDelete(info.FullPath);
                    _logger.Info("SnapshotService", "Pruned old snapshot " + info.FullPath);
                }
            }
            catch (Exception ex)
            {
                _logger.Warn("SnapshotService", "Prune failed: " + ex.Message);
            }
        }

        public List<SnapshotInfo> ListSnapshotsInFolder(string projectFolder)
        {
            List<SnapshotInfo> list = new List<SnapshotInfo>();
            try
            {
                if (string.IsNullOrWhiteSpace(projectFolder) || !Directory.Exists(projectFolder))
                {
                    return list;
                }
                foreach (string path in Directory.GetFiles(projectFolder))
                {
                    string name = Path.GetFileName(path);
                    SnapshotInfo info;
                    if (!SnapshotNaming.TryParseSnapshotFileName(name, out info))
                    {
                        continue;
                    }
                    info.FullPath = path;
                    info.FileName = name;
                    try
                    {
                        FileInfo fi = new FileInfo(path);
                        info.SizeBytes = fi.Length;
                        if (info.Timestamp == DateTime.MinValue)
                        {
                            info.Timestamp = fi.LastWriteTime;
                        }
                    }
                    catch
                    {
                        info.SizeBytes = 0;
                    }
                    list.Add(info);
                }
            }
            catch (Exception ex)
            {
                _logger.Warn("SnapshotService", "Could not list snapshots in " + projectFolder + ": " + ex.Message);
            }
            return list.OrderByDescending(s => s.Timestamp).ToList();
        }

        /// <summary>Project folder names that have snapshots, newest project first is not known, so A-Z.</summary>
        public List<string> ListProjectNames(string rootFolder)
        {
            List<string> names = new List<string>();
            try
            {
                if (!string.IsNullOrWhiteSpace(rootFolder) && Directory.Exists(rootFolder))
                {
                    foreach (string dir in Directory.GetDirectories(rootFolder))
                    {
                        names.Add(Path.GetFileName(dir));
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Warn("SnapshotService", "Could not list snapshot projects: " + ex.Message);
            }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        public long GetSpaceUsedBytes(string rootFolder)
        {
            long total = 0;
            try
            {
                if (string.IsNullOrWhiteSpace(rootFolder) || !Directory.Exists(rootFolder))
                {
                    return 0;
                }
                foreach (string file in Directory.GetFiles(rootFolder, "*", SearchOption.AllDirectories))
                {
                    try { total += new FileInfo(file).Length; }
                    catch { }
                }
            }
            catch
            {
                // Space used is informational only.
            }
            return total;
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // A locked snapshot will be pruned on a later pass.
            }
        }
    }
}
