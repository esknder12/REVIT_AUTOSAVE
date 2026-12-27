using System;
using System.IO;
using System.Runtime.InteropServices;

namespace SafeSave.Engine
{
    /// <summary>
    /// Sends files/folders to the Windows Recycle Bin via SHFileOperation with
    /// FOF_ALLOWUNDO. On a network share there is no Recycle Bin, so callers must
    /// check <see cref="CanUseRecycleBin"/> first and warn + ask again (spec).
    /// </summary>
    public static class RecycleBinService
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEOPSTRUCTW
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 1)]
            public bool[] fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int SHFileOperationW(ref SHFILEOPSTRUCTW lpFileOp);

        private const uint FO_DELETE = 0x0003;
        private const ushort FOF_SILENT = 0x0004;
        private const ushort FOF_NOCONFIRMATION = 0x0010;
        private const ushort FOF_ALLOWUNDO = 0x0040;
        private const ushort FOF_NOERRORUI = 0x0400;

        public static bool CanUseRecycleBin(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    return false;
                }
                if (path.StartsWith("\\\\", StringComparison.Ordinal))
                {
                    return false; // UNC share: no Recycle Bin.
                }
                string root = Path.GetPathRoot(Path.GetFullPath(path));
                if (string.IsNullOrEmpty(root))
                {
                    return false;
                }
                DriveInfo drive = new DriveInfo(root);
                return drive.DriveType != DriveType.Network && drive.DriveType != DriveType.Unknown;
            }
            catch
            {
                return false;
            }
        }

        public static bool MoveToRecycleBin(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    return false;
                }
                SHFILEOPSTRUCTW op = new SHFILEOPSTRUCTW
                {
                    hwnd = IntPtr.Zero,
                    wFunc = FO_DELETE,
                    pFrom = path + "\0\0",
                    pTo = null,
                    fFlags = (ushort)(FOF_SILENT | FOF_NOCONFIRMATION | FOF_ALLOWUNDO | FOF_NOERRORUI),
                    fAnyOperationsAborted = new bool[] { false },
                    hNameMappings = IntPtr.Zero,
                    lpszProgressTitle = null
                };
                int result = SHFileOperationW(ref op);
                bool aborted = op.fAnyOperationsAborted != null && op.fAnyOperationsAborted[0];
                return result == 0 && !aborted && !File.Exists(path) && !Directory.Exists(path);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Permanent delete, only after the caller warned and the user confirmed.</summary>
        public static bool DeletePermanently(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    return false;
                }
                if (File.Exists(path))
                {
                    File.SetAttributes(path, FileAttributes.Normal);
                    File.Delete(path);
                    return !File.Exists(path);
                }
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                    return !Directory.Exists(path);
                }
                return false;
            }
            catch
            {
                return false;
            }
        }
    }
}
