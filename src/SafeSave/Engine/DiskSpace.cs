using System;
using System.IO;

namespace SafeSave.Engine
{
    /// <summary>Free-space check behind the "disk below set limit" safety rule.</summary>
    public static class DiskSpace
    {
        /// <summary>Free megabytes on the drive holding <paramref name="path"/>, or null if unknown.</summary>
        public static long? GetFreeMB(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    return null;
                }
                string root = Path.GetPathRoot(Path.GetFullPath(path));
                if (string.IsNullOrEmpty(root))
                {
                    return null;
                }
                DriveInfo drive = new DriveInfo(root);
                if (!drive.IsReady)
                {
                    return null;
                }
                return drive.AvailableFreeSpace / (1024L * 1024L);
            }
            catch
            {
                return null;
            }
        }
    }
}
