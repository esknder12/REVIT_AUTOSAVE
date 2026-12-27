using System;

namespace SafeSave.Core.Services
{
    /// <summary>Path equality that tolerates UNC vs mapped-drive spelling differences.</summary>
    public static class PathComparison
    {
        public static string Normalize(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }
            string p = path.Trim()
                .Replace('/', '\\')
                .TrimEnd('\\');
            return p.ToLowerInvariant();
        }

        public static bool PathsEqual(string a, string b)
        {
            string na = Normalize(a);
            string nb = Normalize(b);
            if (na.Length == 0 || nb.Length == 0)
            {
                return false;
            }
            if (string.Equals(na, nb, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            // Same final folder + file name under a UNC root vs a drive-letter root:
            // compare the last two segments (…\Folder\File.rvt).
            string tailA = LastSegments(na, 2);
            string tailB = LastSegments(nb, 2);
            return tailA.Length > 0 && string.Equals(tailA, tailB, StringComparison.OrdinalIgnoreCase);
        }

        private static string LastSegments(string normalized, int count)
        {
            string[] parts = normalized.Split('\\');
            if (parts.Length <= count)
            {
                return normalized;
            }
            string[] tail = new string[count];
            Array.Copy(parts, parts.Length - count, tail, 0, count);
            return string.Join("\\", tail);
        }
    }
}
