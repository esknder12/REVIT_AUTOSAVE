using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using SafeSave.Core.Models;
using SafeSave.Core.Services;

namespace SafeSave.Engine
{
    /// <summary>
    /// Owns the three settings layers on disk and merges them (see SettingsMerger):
    ///
    ///   Company : %ProgramData%\SafeSave\company.settings.json
    ///             Deployed by a BIM manager. When "Locked" is true its values win.
    ///   User    : %LocalAppData%\SafeSave\settings.user.json
    ///   Project : %LocalAppData%\SafeSave\projects\<hash>.json  (per-project on/off)
    ///
    /// Company name, logo and server paths live in settings only, never in code.
    /// Serialisation uses DataContractJsonSerializer (built into .NET Framework 4.8
    /// and .NET 8/10) so no third-party JSON library is needed.
    /// </summary>
    public class SettingsStore
    {
        private readonly Logger _logger;
        private readonly Dictionary<string, ProjectSettingsFile> _projectCache =
            new Dictionary<string, ProjectSettingsFile>(StringComparer.OrdinalIgnoreCase);

        public SettingsStore(Logger logger)
        {
            _logger = logger;
            Company = new CompanySettingsFile { Locked = false, Values = new SettingsLayer() };
            User = new SettingsLayer();
            Reload();
        }

        public CompanySettingsFile Company { get; private set; }
        public SettingsLayer User { get; private set; }

        public bool CompanyLocked
        {
            get { return Company != null && Company.Locked; }
        }

        public static string CompanyFolder
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "SafeSave");
            }
        }

        public static string UserFolder
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SafeSave");
            }
        }

        public string CompanyPath
        {
            get { return Path.Combine(CompanyFolder, "company.settings.json"); }
        }

        public string UserPath
        {
            get { return Path.Combine(UserFolder, "settings.user.json"); }
        }

        public void Reload()
        {
            try
            {
                CompanySettingsFile company = ReadJson<CompanySettingsFile>(CompanyPath);
                if (company != null)
                {
                    Company = company;
                    if (Company.Values == null) Company.Values = new SettingsLayer();
                }
            }
            catch (Exception ex)
            {
                _logger.Warn("SettingsStore", "Could not read company settings: " + ex.Message);
            }

            try
            {
                SettingsLayer user = ReadJson<SettingsLayer>(UserPath);
                if (user != null)
                {
                    User = user;
                }
            }
            catch (Exception ex)
            {
                _logger.Warn("SettingsStore", "Could not read user settings: " + ex.Message);
            }
        }

        /// <summary>Effective settings for a document path/title (project layer included if known).</summary>
        public EffectiveSettings LoadEffectiveFor(string projectPath, string projectTitle)
        {
            SettingsLayer projectLayer = null;
            ProjectSettingsFile pf = GetProjectSettings(projectPath, projectTitle, false);
            if (pf != null)
            {
                projectLayer = pf.Values;
            }
            return SettingsMerger.Merge(
                Company != null ? Company.Values : null,
                CompanyLocked,
                User,
                projectLayer);
        }

        /// <summary>Effective settings with no project layer (used before any document is open).</summary>
        public EffectiveSettings LoadEffectiveGlobal()
        {
            return SettingsMerger.Merge(
                Company != null ? Company.Values : null,
                CompanyLocked,
                User,
                null);
        }

        public void SaveUser(SettingsLayer layer)
        {
            User = layer ?? new SettingsLayer();
            WriteJson(UserPath, User);
        }

        public ProjectSettingsFile GetProjectSettings(string projectPath, string projectTitle, bool createIfMissing)
        {
            string key = ProjectKey(projectPath, projectTitle);
            lock (_projectCache)
            {
                ProjectSettingsFile cached;
                if (_projectCache.TryGetValue(key, out cached))
                {
                    return cached;
                }

                string path = ProjectFilePath(key);
                ProjectSettingsFile file = null;
                try
                {
                    file = ReadJson<ProjectSettingsFile>(path);
                }
                catch (Exception ex)
                {
                    _logger.Warn("SettingsStore", "Could not read project settings: " + ex.Message);
                }

                if (file == null && createIfMissing)
                {
                    file = new ProjectSettingsFile
                    {
                        ProjectPath = projectPath ?? string.Empty,
                        FirstRunDecided = false,
                        Values = new SettingsLayer()
                    };
                }
                if (file != null)
                {
                    if (file.Values == null) file.Values = new SettingsLayer();
                    _projectCache[key] = file;
                }
                return file;
            }
        }

        public void SaveProjectSettings(ProjectSettingsFile file)
        {
            if (file == null)
            {
                return;
            }
            lock (_projectCache)
            {
                string key = ProjectKey(file.ProjectPath, null);
                // The cache is keyed by the same hash the loader uses; when the path
                // is empty the loader falls back to the title, so only cache by path
                // when we have one and always write through to disk.
                _projectCache[key] = file;
                WriteJson(ProjectFilePath(key), file);
            }
        }

        /// <summary>
        /// Saves a project file under the exact key its loader will use.
        /// ServiceContext always passes the document's current path/title here.
        /// </summary>
        public void SaveProjectSettingsFor(string projectPath, string projectTitle, ProjectSettingsFile file)
        {
            if (file == null)
            {
                return;
            }
            file.ProjectPath = projectPath ?? file.ProjectPath ?? string.Empty;
            string key = ProjectKey(projectPath, projectTitle);
            lock (_projectCache)
            {
                _projectCache[key] = file;
                WriteJson(ProjectFilePath(key), file);
            }
        }

        public void ExportUserSettings(string path)
        {
            WriteJson(path, User);
        }

        public bool ImportUserSettings(string path, out string error)
        {
            error = null;
            try
            {
                SettingsLayer layer = ReadJson<SettingsLayer>(path);
                if (layer == null)
                {
                    error = "The file does not contain SafeSave settings.";
                    return false;
                }
                SaveUser(layer);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static string ProjectKey(string projectPath, string projectTitle)
        {
            string basis = !string.IsNullOrWhiteSpace(projectPath)
                ? PathComparison.Normalize(projectPath)
                : (projectTitle ?? string.Empty).Trim().ToLowerInvariant();
            if (basis.Length == 0)
            {
                basis = "unknown-project";
            }
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(basis));
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash)
                {
                    sb.Append(b.ToString("x2"));
                }
                return sb.ToString();
            }
        }

        private static string ProjectFilePath(string key)
        {
            return Path.Combine(UserFolder, "projects", key + ".json");
        }

        internal static void WriteJson<T>(string path, T value)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            using (MemoryStream ms = new MemoryStream())
            {
                DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(T));
                serializer.WriteObject(ms, value);
                File.WriteAllText(path, Encoding.UTF8.GetString(ms.ToArray()));
            }
        }

        internal static T ReadJson<T>(string path)
        {
            if (!File.Exists(path))
            {
                return default(T);
            }
            string text = File.ReadAllText(path, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(text))
            {
                return default(T);
            }
            using (MemoryStream ms = new MemoryStream(Encoding.UTF8.GetBytes(text)))
            {
                DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(T));
                return (T)serializer.ReadObject(ms);
            }
        }
    }
}
