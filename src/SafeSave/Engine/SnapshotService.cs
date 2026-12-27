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
    /// saved file is copied beside the project file (or into a custom
    /// SnapshotFolder) as <Project>.0001.rvt, <Project>.0002.rvt, ... (v1.0.14)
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
        /// Snapshot FOLDER for a project file. v1.0.12 (pilot request): no
        /// subfolders - by default snapshots are written directly into the
        /// project file's own folder, Revit-style numbered names beside the
        /// main file. A custom SnapshotFolder setting wins (shared folder,
        /// still flat). Several projects may share one folder; snapshot
        /// files are distinguished by their project-name prefix.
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
                return dir;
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

                string folder = GetSnapshotRoot(sourcePath, settings);
                Directory.CreateDirectory(folder);

                // Plain numbered snapshot beside the project file
                // (v1.0.14, pilot request): project name + sequence ONLY,
                // e.g. XAPARTMENT_271226.0001.rvt, .0002, .0003 - no date,
                // time or other text. Next number is one past this
                // project's highest existing sequence; an existing file
                // is never overwritten.
                string dest;
                int sequence = GetNextSnapshotSequence(folder, projectFileName);
                while (true)
                {
                    string fileName = SnapshotNaming.BuildSnapshotFileName(projectFileName, sequence);
                    dest = Path.Combine(folder, fileName);
                    if (!File.Exists(dest)) break;
                    sequence++;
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

                Prune(folder, settings, projectFileName);
                return result;
            }
            catch (Exception ex)
            {
                result.Error = ex.Message;
                _logger.Error("SnapshotService", "Snapshot copy failed for " + sourcePath, ex);
                return result;
            }
        }

        /// <summary>Next plain-numbered sequence (.0001, .0002, ...) for a
        /// project in a folder: one past the highest existing sequence.</summary>
        private int GetNextSnapshotSequence(string folder, string projectFileName)
        {
            int max = 0;
            foreach (SnapshotInfo info in ListSnapshotsInFolder(folder, projectFileName))
            {
                if (info.Sequence > max)
                {
                    max = info.Sequence;
                }
            }
            return max + 1;
        }

        /// <summary>Delete oldest snapshots beyond the count/size limits. Never deletes the newest.</summary>
        public void Prune(string projectFolder, EffectiveSettings settings, string projectFileName)
        {
            try
            {
                // Scoped to this project: the folder may be shared with other
                // projects' files (default beside-file location).
                List<SnapshotInfo> snapshots = ListSnapshotsInFolder(projectFolder, projectFileName);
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

        public List<SnapshotInfo> ListSnapshotsInFolder(string projectFolder, string projectFileName = null)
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
                    if (!string.IsNullOrWhiteSpace(projectFileName) &&
                        !string.Equals(info.ProjectName,
                            SnapshotNaming.SanitizeProjectName(projectFileName),
                            StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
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

        /// <summary>Total size of one project's snapshots in a (possibly
        /// shared) folder - used by Settings space-used (v1.0.12 flat layout).</summary>
        public long GetProjectSnapshotBytes(string folder, string projectFileName)
        {
            try
            {
                long total = 0;
                foreach (SnapshotInfo info in ListSnapshotsInFolder(folder, projectFileName))
                {
                    total += Math.Max(0, info.SizeBytes);
                }
                return total;
            }
            catch
            {
                return 0;
            }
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
