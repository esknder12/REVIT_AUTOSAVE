using System;
using System.IO;
using System.Text;

namespace SafeSave.Engine
{
    /// <summary>
    /// Rolling daily log:  %LocalAppData%\SafeSave\Logs\safesave-yyyyMMdd.log
    /// Thread-safe. Logging must never throw into Revit, so every failure is swallowed.
    /// No telemetry: the log only ever stays on this machine.
    /// </summary>
    public class Logger
    {
        private readonly object _lock = new object();
        private string _folder;

        public Logger(string folder)
        {
            _folder = string.IsNullOrWhiteSpace(folder)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SafeSave", "Logs")
                : folder;
        }

        public string Folder
        {
            get { return _folder; }
            set
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    _folder = value;
                }
            }
        }

        public void Info(string source, string message)
        {
            Write("INFO", source, message, null);
        }

        public void Warn(string source, string message)
        {
            Write("WARN", source, message, null);
        }

        public void Error(string source, string message, Exception exception)
        {
            Write("ERROR", source, message, exception);
        }

        private void Write(string level, string source, string message, Exception exception)
        {
            try
            {
                string line = string.Format(
                    "{0} [{1}] [{2}] {3}",
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"),
                    level,
                    source ?? "SafeSave",
                    message ?? string.Empty);
                if (exception != null)
                {
                    line += Environment.NewLine + exception.ToString();
                }

                lock (_lock)
                {
                    Directory.CreateDirectory(_folder);
                    string path = Path.Combine(_folder, "safesave-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
                    File.AppendAllText(path, line + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch
            {
                // A logger that can throw would take Revit down with it. Stay silent.
            }
        }
    }
}
