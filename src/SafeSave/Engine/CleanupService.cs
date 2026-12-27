using System;
using System.Collections.Generic;
using System.IO;
using SafeSave.Core.Services;

namespace SafeSave.Engine
{
    /// <summary>
    /// Backup cleanup scanner (spec: scan, preview, then Recycle Bin).
    ///
    /// Safety rules enforced here, before the planner even runs:
    ///  - only numbered backup files (Name.0001.rvt / .rfa) are candidates;
    ///  - a backup *folder* (Name_backup) is a candidate only when its sibling
    ///    model exists and is provably NOT a central model (BasicFileInfo);
    ///  - central model files and their backup folders are never candidates.
    /// Scanning runs on a background thread; it never touches the Revit API.
    /// </summary>
    public class CleanupService
    {
        private readonly Logger _logger;

        public CleanupService(Logger logger)
        {
            _logger = logger;
        }

        public List<BackupCandidate> Scan(string rootFolder, bool includeSubfolders, IEnumerable<string> centralModelPaths)
        {
            List<BackupCandidate> results = new List<BackupCandidate>();
            if (string.IsNullOrWhiteSpace(rootFolder) || !Directory.Exists(rootFolder))
            {
                return results;
            }

            HashSet<string> centralSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (centralModelPaths != null)
            {
                foreach (string p in centralModelPaths)
                {
                    if (!string.IsNullOrWhiteSpace(p))
                    {
                        centralSet.Add(PathComparison.Normalize(p));
                    }
                }
            }

            List<string> folders = new List<string>();
            CollectFolders(rootFolder, includeSubfolders, folders);

            foreach (string folder in folders)
            {
                CollectFromFolder(folder, centralSet, results);
            }
            return results;
        }

        private void CollectFolders(string root, bool recursive, List<string> folders)
        {
            Stack<string> pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                string current = pending.Pop();
                folders.Add(current);
                if (!recursive)
                {
                    continue;
                }
                try
                {
                    foreach (string sub in Directory.GetDirectories(current))
                    {
                        // Never descend into backup folders looking for more backups.
                        string name = Path.GetFileName(sub);
                        if (BackupMatcher.IsBackupFolderName(name))
                        {
                            continue;
                        }
                        pending.Push(sub);
                    }
                }
                catch (Exception ex)
                {
                    _logger.Warn("CleanupService", "Could not list " + current + ": " + ex.Message);
                }
            }
        }

        private void CollectFromFolder(string folder, HashSet<string> centralSet, List<BackupCandidate> results)
        {
            // Backup folders first (handled as units, only where safe).
            try
            {
                foreach (string dir in Directory.GetDirectories(folder))
                {
                    string name = Path.GetFileName(dir);
                    if (!BackupMatcher.IsBackupFolderName(name))
                    {
                        continue;
                    }
                    string baseName = BackupMatcher.BackupFolderBaseName(name);
                    string sibling = FindSiblingModel(dir, baseName);
                    if (sibling == null)
                    {
                        continue; // No sibling model: cannot prove this is not a central backup folder.
                    }
                    if (IsCentralModel(sibling, centralSet))
                    {
                        continue; // Central backup folders are never touched.
                    }
                    try
                    {
                        DirectoryInfo di = new DirectoryInfo(dir);
                        results.Add(new BackupCandidate
                        {
                            FullPath = dir,
                            FileName = name,
                            IsBackupFolder = true,
                            Number = 0,
                            LastWriteTime = di.LastWriteTime,
                            SizeBytes = DirectorySize(dir),
                            IsCentralModel = false
                        });
                    }
                    catch
                    {
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Warn("CleanupService", "Could not scan folders in " + folder + ": " + ex.Message);
            }

            try
            {
                foreach (string file in Directory.GetFiles(folder))
                {
                    string name = Path.GetFileName(file);
                    int number;
                    if (!BackupMatcher.TryParseNumberedBackup(name, out number))
                    {
                        continue;
                    }
                    string baseName = BackupMatcher.NumberedBackupBaseName(name);
                    string sibling = string.IsNullOrEmpty(baseName) ? null : Path.Combine(folder, baseName);
                    bool isCentral = sibling != null && IsCentralModel(sibling, centralSet);
                    try
                    {
                        FileInfo fi = new FileInfo(file);
                        results.Add(new BackupCandidate
                        {
                            FullPath = file,
                            FileName = name,
                            IsBackupFolder = false,
                            Number = number,
                            LastWriteTime = fi.LastWriteTime,
                            SizeBytes = fi.Length,
                            IsCentralModel = isCentral
                        });
                    }
                    catch
                    {
                        // Vanished mid-scan; skip it.
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Warn("CleanupService", "Could not scan files in " + folder + ": " + ex.Message);
            }
        }

        private static string FindSiblingModel(string backupFolder, string baseName)
        {
            string dir = Path.GetDirectoryName(backupFolder);
            if (string.IsNullOrEmpty(dir))
            {
                return null;
            }
            foreach (string ext in new[] { ".rvt", ".rfa" })
            {
                string candidate = Path.Combine(dir, baseName + ext);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            return null;
        }

        private static bool IsCentralModel(string modelPath, HashSet<string> centralSet)
        {
            if (centralSet.Contains(PathComparison.Normalize(modelPath)))
            {
                return true;
            }
            return ModelClassifier.IsCentralFileOnDisk(modelPath);
        }

        private static long DirectorySize(string folder)
        {
            long total = 0;
            try
            {
                foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                {
                    try { total += new FileInfo(file).Length; }
                    catch { }
                }
            }
            catch
            {
                // Partial size is fine for a preview.
            }
            return total;
        }
    }
}
