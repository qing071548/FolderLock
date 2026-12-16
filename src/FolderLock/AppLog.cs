using System;
using System.IO;
using System.Text;

namespace FolderLock
{
    internal static class AppLog
    {
        private static readonly object Gate = new object();
        private static string _path;

        public static void Init(string dataDir)
        {
            try
            {
                Directory.CreateDirectory(dataDir);
                _path = Path.Combine(dataDir, "folderlock.log");
            }
            catch { _path = null; }
        }

        public static void Info(string message)
        {
            Write("INFO", message);
        }

        public static void Error(string message, Exception ex)
        {
            Write("ERROR", message + (ex == null ? "" : " — " + ex.GetType().Name + ": " + ex.Message));
        }

        private static void Write(string level, string message)
        {
            try
            {
                lock (Gate)
                {
                    if (String.IsNullOrEmpty(_path)) return;
                    FileInfo fi = new FileInfo(_path);
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024) File.Delete(_path);
                    File.AppendAllText(_path,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + level + "] " + message + Environment.NewLine,
                        Encoding.UTF8);
                }
            }
            catch { }
        }
    }
}
