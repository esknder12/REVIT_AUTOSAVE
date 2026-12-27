using System;
using System.Runtime.InteropServices;
using System.Text;

namespace SafeSave.UI
{
    /// <summary>
    /// Native folder picker (SHBrowseForFolder) so no WinForms reference is
    /// needed on any target framework (.NET Framework 4.8, .NET 8, .NET 10).
    /// </summary>
    public static class FolderBrowser
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct BrowseInfo
        {
            public IntPtr hwndOwner;
            public IntPtr pidlRoot;
            public string pszDisplayName;
            public string lpszTitle;
            public uint ulFlags;
            public IntPtr lpfn;
            public IntPtr lParam;
            public int iImage;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern IntPtr SHBrowseForFolder(ref BrowseInfo lpbi);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SHGetPathFromIDList(IntPtr pidl, StringBuilder pszPath);

        [DllImport("ole32.dll")]
        private static extern void CoTaskMemFree(IntPtr pv);

        private const uint BIF_RETURNONLYFSDIRS = 0x0001;
        private const uint BIF_NEWDIALOGSTYLE = 0x0040;

        public static string SelectFolder(string title, string initialFolder)
        {
            StringBuilder displayName = new StringBuilder(260);
            BrowseInfo info = new BrowseInfo
            {
                hwndOwner = IntPtr.Zero,
                pidlRoot = IntPtr.Zero,
                pszDisplayName = displayName.ToString(),
                lpszTitle = title ?? string.Empty,
                ulFlags = BIF_RETURNONLYFSDIRS | BIF_NEWDIALOGSTYLE,
                lpfn = IntPtr.Zero,
                lParam = IntPtr.Zero
            };

            IntPtr pidl = SHBrowseForFolder(ref info);
            if (pidl == IntPtr.Zero)
            {
                return null;
            }
            try
            {
                StringBuilder path = new StringBuilder(512);
                if (SHGetPathFromIDList(pidl, path))
                {
                    return path.ToString();
                }
                return null;
            }
            finally
            {
                CoTaskMemFree(pidl);
            }
        }
    }
}
