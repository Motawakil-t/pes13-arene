using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;

namespace PES13Arena.Core
{
    /// <summary>Error with a localisation key. The UI turns Key + Args into text.</summary>
    public class LauncherException : Exception
    {
        public string Key { get; private set; }
        public object[] Args { get; private set; }
        public LauncherException(string key, string technical, params object[] args)
            : base(technical) { Key = key; Args = args ?? new object[0]; }
        public LauncherException(string key, string technical, Exception inner, params object[] args)
            : base(technical, inner) { Key = key; Args = args ?? new object[0]; }
    }

    public static class AppInfo
    {
        public static string VersionString
        {
            get
            {
                var v = typeof(AppInfo).Assembly.GetName().Version;
                return v.Major + "." + v.Minor + "." + v.Build;
            }
        }
        public static Version Version { get { return typeof(AppInfo).Assembly.GetName().Version; } }
        public static string UserAgent { get { return "PES13Arena-Launcher/" + VersionString; } }
    }

    public static class AppPaths
    {
        static string _dataDir;
        public static string ExeDir { get { return AppDomain.CurrentDomain.BaseDirectory; } }
        public static bool IsPortable { get { return File.Exists(Path.Combine(ExeDir, "portable.flag")); } }

        /// <summary>Tests may point the launcher at a temp folder.</summary>
        public static void OverrideDataDir(string dir) { _dataDir = dir; Directory.CreateDirectory(dir); }

        public static string DataDir
        {
            get
            {
                if (_dataDir == null)
                {
                    string root = IsPortable
                        ? Path.Combine(ExeDir, "data")
                        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PES13Arena");
                    Directory.CreateDirectory(root);
                    _dataDir = root;
                }
                return _dataDir;
            }
        }
        public static string LogsDir { get { return Sub("logs"); } }
        public static string BackupsDir { get { return Sub("backups"); } }
        public static string DownloadsDir { get { return Sub("downloads"); } }
        public static string SettingsFile { get { return Path.Combine(DataDir, "settings.json"); } }
        static string Sub(string n) { string p = Path.Combine(DataDir, n); Directory.CreateDirectory(p); return p; }
    }

    public static class Logger
    {
        static readonly object Gate = new object();

        public static void Info(string m) { Write("INFO", m); }
        public static void Warn(string m) { Write("WARN", m); }
        public static void Error(string m, Exception ex) { Write("ERROR", ex == null ? m : m + " | " + Sanitize(ex.ToString())); }

        /// <summary>Removes the Windows user name from logged text. No personal data is kept.</summary>
        public static string Sanitize(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            try
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(profile)) s = s.Replace(profile, "%USERPROFILE%");
                if (!string.IsNullOrEmpty(Environment.UserName) && Environment.UserName.Length > 2)
                    s = s.Replace(Environment.UserName, "<user>");
            }
            catch { }
            return s;
        }

        static void Write(string level, string message)
        {
            try
            {
                lock (Gate)
                {
                    string file = Path.Combine(AppPaths.LogsDir, "launcher-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
                    File.AppendAllText(file, DateTime.Now.ToString("HH:mm:ss.fff") + " [" + level + "] " + Sanitize(message) + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { /* logging must never crash the launcher */ }
        }

        public static void PruneOld(int keepDays)
        {
            try
            {
                foreach (string f in Directory.GetFiles(AppPaths.LogsDir, "launcher-*.log"))
                    if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-keepDays)) File.Delete(f);
            }
            catch { }
        }
    }

    public static class Json
    {
        public static T Read<T>(string text) where T : class
        {
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(text)))
                return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(ms);
        }

        public static string Write<T>(T obj)
        {
            using (var ms = new MemoryStream())
            {
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, Encoding.UTF8, false, true, "  "))
                    new DataContractJsonSerializer(typeof(T)).WriteObject(w, obj);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        /// <summary>Write via temp file then replace, so a crash never leaves half a file.</summary>
        public static void AtomicWrite(string path, string text)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
    }

    public static class Sha256Util
    {
        public static string HashFile(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920))
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return Hex(sha.ComputeHash(fs));
        }

        public static string HashBytes(byte[] data)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create()) return Hex(sha.ComputeHash(data));
        }

        public static string Hex(byte[] b)
        {
            var sb = new StringBuilder(b.Length * 2);
            foreach (byte x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        public static bool IsValidHex(string s)
        {
            if (s == null || s.Length != 64) return false;
            foreach (char c in s) if (!Uri.IsHexDigit(c)) return false;
            return true;
        }

        public static bool Equal(string a, string b)
        {
            return a != null && b != null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }

    public static class UrlRules
    {
        /// <summary>Only absolute https URLs are accepted for downloads and web calls.</summary>
        public static bool IsHttps(string url)
        {
            Uri u;
            return !string.IsNullOrWhiteSpace(url) && Uri.TryCreate(url, UriKind.Absolute, out u) && u.Scheme == Uri.UriSchemeHttps;
        }
    }
}
