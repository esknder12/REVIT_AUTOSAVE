using System;
using Autodesk.Revit.DB;
using SafeSave.Core.Models;
using SafeSave.Core.Services;

namespace SafeSave.Engine
{
    /// <summary>
    /// Decides what kind of document is open, using the properties named in the spec:
    /// Document.IsModifiable / IsReadOnly / PathName / IsWorkshared / IsModelInCloud,
    /// plus IsFamilyDocument, IsLinked, IsDetached and the central-model path.
    ///
    /// Central-model detection compares PathName with the central path (and with
    /// BasicFileInfo.IsCentral) so a central file opened directly is recognised
    /// even when shown through a mapped drive letter instead of a UNC path.
    /// </summary>
    public static class ModelClassifier
    {
        public static ModelKind Classify(Document doc, out string centralPath, out bool isCentralDirect)
        {
            centralPath = null;
            isCentralDirect = false;
            if (doc == null)
            {
                return ModelKind.UnsavedNew;
            }

            try
            {
                if (SafeBool(() => doc.IsFamilyDocument))
                {
                    return ModelKind.FamilyDocument;
                }
                if (SafeBool(() => doc.IsLinked))
                {
                    return ModelKind.Linked;
                }
                if (SafeBool(() => doc.IsModelInCloud))
                {
                    return SafeBool(() => doc.IsWorkshared)
                        ? ModelKind.CloudWorkshared
                        : ModelKind.Cloud;
                }
                if (SafeBool(() => doc.IsDetached))
                {
                    return ModelKind.Detached;
                }
                if (string.IsNullOrWhiteSpace(SafeString(() => doc.PathName)))
                {
                    return ModelKind.UnsavedNew;
                }
                if (SafeBool(() => doc.IsWorkshared))
                {
                    centralPath = GetCentralPathVisible(doc);
                    isCentralDirect = DetectCentralDirect(doc, centralPath);
                    return isCentralDirect
                        ? ModelKind.CentralOpenedDirectly
                        : ModelKind.CentralLocalCopy;
                }
                return ModelKind.Local;
            }
            catch
            {
                return ModelKind.Local;
            }
        }

        public static string GetCentralPathVisible(Document doc)
        {
            try
            {
                ModelPath mp = doc.GetWorksharingCentralModelPath();
                if (mp != null)
                {
                    return ModelPathUtils.ConvertModelPathToUserVisiblePath(mp);
                }
            }
            catch
            {
                // Not workshared / not saved yet: no central path.
            }
            try
            {
                string pathName = doc.PathName;
                if (!string.IsNullOrWhiteSpace(pathName) && System.IO.File.Exists(pathName))
                {
                    BasicFileInfo info = BasicFileInfo.Extract(pathName);
                    if (info != null && !string.IsNullOrWhiteSpace(info.CentralPath))
                    {
                        return info.CentralPath;
                    }
                }
            }
            catch
            {
                // Header unreadable right now; the path comparison may still work.
            }
            return null;
        }

        public static bool IsCentralFileOnDisk(string pathName)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(pathName) || !System.IO.File.Exists(pathName))
                {
                    return false;
                }
                BasicFileInfo info = BasicFileInfo.Extract(pathName);
                return info != null && info.IsCentral;
            }
            catch
            {
                return false;
            }
        }

        private static bool DetectCentralDirect(Document doc, string centralPath)
        {
            string pathName = SafeString(() => doc.PathName);

            try
            {
                if (!string.IsNullOrWhiteSpace(pathName) && System.IO.File.Exists(pathName))
                {
                    BasicFileInfo info = BasicFileInfo.Extract(pathName);
                    if (info != null && info.IsCentral)
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }

            if (!string.IsNullOrWhiteSpace(centralPath) &&
                !string.IsNullOrWhiteSpace(pathName) &&
                PathComparison.PathsEqual(pathName, centralPath))
            {
                return true;
            }
            return false;
        }

        internal static bool SafeBool(Func<bool> getter)
        {
            try { return getter(); }
            catch { return false; }
        }

        internal static string SafeString(Func<string> getter)
        {
            try { return getter(); }
            catch { return null; }
        }
    }
}
