using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace PES13Arena.Core
{
    public enum GameStatus { NotConfigured, FolderMissing, ExeMissing, ExeInvalid, Valid }
    public enum PatchState { Unknown, NotPatched, Patched, PatchedUserAsserted }

    public class GameInstallInfo
    {
        public GameStatus Status;
        public string Folder = "";
        public string ExePath = "";
        public long ExeSize;
        public string FileVersion = "";
        public bool Is32Bit;
        public bool IsValid { get { return Status == GameStatus.Valid; } }
    }

    public static class GameValidator
    {
        public const string ExeName = "pes2013.exe";
        public const long MinExeBytes = 1024 * 1024;           // a real game exe is far larger than 1 MB
        public const long MaxExeBytes = 512L * 1024 * 1024;

        /// <summary>Accepts the game folder or the full path to pes2013.exe.</summary>
        public static GameInstallInfo Validate(string path)
        {
            var info = new GameInstallInfo();
            if (string.IsNullOrWhiteSpace(path)) { info.Status = GameStatus.NotConfigured; return info; }
            try
            {
                string folder = path.Trim().Trim('"');
                if (File.Exists(folder)) folder = Path.GetDirectoryName(folder);
                info.Folder = folder ?? "";
                if (!Directory.Exists(folder)) { info.Status = GameStatus.FolderMissing; return info; }

                string exe = Path.Combine(folder, ExeName);
                info.ExePath = exe;
                if (!File.Exists(exe)) { info.Status = GameStatus.ExeMissing; return info; }

                var fi = new FileInfo(exe);
                info.ExeSize = fi.Length;
                if (fi.Length < MinExeBytes || fi.Length > MaxExeBytes) { info.Status = GameStatus.ExeInvalid; return info; }

                ushort machine;
                if (!ReadPeMachine(exe, out machine)) { info.Status = GameStatus.ExeInvalid; return info; }
                info.Is32Bit = machine == 0x014c;
                try { info.FileVersion = FileVersionInfo.GetVersionInfo(exe).FileVersion ?? ""; } catch { }
                info.Status = GameStatus.Valid;
            }
            catch (Exception ex)
            {
                Logger.Error("validate game failed", ex);
                info.Status = GameStatus.ExeInvalid;
            }
            return info;
        }

        /// <summary>True when the file has a valid MZ and PE header. Returns the machine type.</summary>
        public static bool ReadPeMachine(string file, out ushort machine)
        {
            machine = 0;
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (fs.Length < 256) return false;
                var br = new BinaryReader(fs);
                if (br.ReadUInt16() != 0x5A4D) return false;           // "MZ"
                fs.Seek(0x3C, SeekOrigin.Begin);
                int pe = br.ReadInt32();
                if (pe < 64 || pe > fs.Length - 8) return false;
                fs.Seek(pe, SeekOrigin.Begin);
                if (br.ReadUInt32() != 0x00004550) return false;       // "PE\0\0"
                machine = br.ReadUInt16();
                return true;
            }
        }
    }

    public static class GameLocator
    {
        public static List<string> Candidates(string savedPath, IEnumerable<string> extraRoots)
        {
            var list = new List<string>();
            Action<string> add = p => { if (!string.IsNullOrWhiteSpace(p) && !list.Contains(p)) list.Add(p); };

            add(savedPath);
            foreach (string r in RegistryCandidates()) add(r);

            string[] tails =
            {
                @"Program Files (x86)\KONAMI\Pro Evolution Soccer 2013",
                @"Program Files\KONAMI\Pro Evolution Soccer 2013",
                @"Games\Pro Evolution Soccer 2013", @"Games\PES 2013", @"PES 2013", @"Pro Evolution Soccer 2013"
            };
            var roots = new List<string>();
            if (extraRoots != null) roots.AddRange(extraRoots);
            try { foreach (var d in DriveInfo.GetDrives()) if (d.DriveType == DriveType.Fixed && d.IsReady) roots.Add(d.RootDirectory.FullName); }
            catch { }
            foreach (string root in roots) foreach (string t in tails) add(Path.Combine(root, t));
            return list;
        }

        static IEnumerable<string> RegistryCandidates()
        {
            var found = new List<string>();
            foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                try
                {
                    using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    {
                        foreach (string sub in new[] { @"SOFTWARE\KONAMI\Pro Evolution Soccer 2013", @"SOFTWARE\Konami\Pro Evolution Soccer 2013" })
                            using (var k = hklm.OpenSubKey(sub))
                                if (k != null) { var v = k.GetValue("installdir") as string; if (!string.IsNullOrEmpty(v)) found.Add(v); }

                        using (var un = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                        {
                            if (un == null) continue;
                            foreach (string name in un.GetSubKeyNames())
                                using (var k = un.OpenSubKey(name))
                                {
                                    if (k == null) continue;
                                    string dn = k.GetValue("DisplayName") as string;
                                    if (dn == null) continue;
                                    if (dn.IndexOf("Pro Evolution Soccer 2013", StringComparison.OrdinalIgnoreCase) < 0 &&
                                        dn.IndexOf("PES 2013", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                    string loc = k.GetValue("InstallLocation") as string;
                                    if (!string.IsNullOrEmpty(loc)) found.Add(loc);
                                }
                        }
                    }
                }
                catch (Exception ex) { Logger.Warn("registry scan: " + ex.Message); }
            }
            return found;
        }

        public static Task<GameInstallInfo> FindAsync(string savedPath, IEnumerable<string> extraRoots = null)
        {
            return Task.Run(() =>
            {
                foreach (string c in Candidates(savedPath, extraRoots))
                {
                    var info = GameValidator.Validate(c);
                    if (info.IsValid) return info;
                }
                return new GameInstallInfo { Status = GameStatus.NotConfigured };
            });
        }
    }

    public static class PatchDetector
    {
        /// <summary>Compares the game exe hash with known hashes. Unknown stays Unknown; nothing is guessed.</summary>
        public static Task<PatchState> DetectAsync(GameInstallInfo g, PatchManifest m, AppSettings s)
        {
            return Task.Run(() =>
            {
                if (g == null || !g.IsValid) return PatchState.Unknown;
                string h = Sha256Util.HashFile(g.ExePath);
                foreach (string x in m.PatchedExeSha256) if (Sha256Util.Equal(x, h)) return PatchState.Patched;
                foreach (string x in m.UnpatchedExeSha256) if (Sha256Util.Equal(x, h)) return PatchState.NotPatched;
                if (Sha256Util.Equal(s.UserTrustedPatchedExeSha256, h)) return PatchState.PatchedUserAsserted;
                return PatchState.Unknown;
            });
        }
    }
}
