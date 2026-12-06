using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PES13Arena.Core
{
    public static class Downloader
    {
        /// <summary>
        /// Downloads over HTTPS only, checks the size while streaming and checks SHA256 at the end.
        /// The file is kept only when everything matches.
        /// </summary>
        public static async Task DownloadVerifiedAsync(string url, string dest, long expectedSize, string expectedSha256,
            IProgress<double> progress, CancellationToken ct)
        {
            if (!UrlRules.IsHttps(url)) throw new LauncherException("Err_NotHttps", "non-https url blocked");
            if (!Sha256Util.IsValidHex(expectedSha256)) throw new LauncherException("Err_BadManifest", "sha256 missing");
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            string part = dest + ".part";
            try
            {
                using (var handler = new HttpClientHandler { AllowAutoRedirect = true })
                using (var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(30) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
                    using (var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                    {
                        if (resp.RequestMessage.RequestUri.Scheme != Uri.UriSchemeHttps)
                            throw new LauncherException("Err_NotHttps", "redirected to non-https");
                        if (!resp.IsSuccessStatusCode)
                            throw new LauncherException("Err_Http", "http " + (int)resp.StatusCode, (int)resp.StatusCode);
                        long? len = resp.Content.Headers.ContentLength;
                        if (len.HasValue && expectedSize > 0 && len.Value != expectedSize)
                            throw new LauncherException("Err_SizeMismatch", "content-length " + len + " != " + expectedSize);

                        using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                        using (var sha = System.Security.Cryptography.SHA256.Create())
                        {
                            var buf = new byte[81920]; long total = 0; int n; int lastPct = -1;
                            while ((n = await src.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false)) > 0)
                            {
                                total += n;
                                if (expectedSize > 0 && total > expectedSize) throw new LauncherException("Err_SizeMismatch", "stream larger than expected");
                                sha.TransformBlock(buf, 0, n, null, 0);
                                await dst.WriteAsync(buf, 0, n, ct).ConfigureAwait(false);
                                if (progress != null && expectedSize > 0)
                                {
                                    int pct = (int)(total * 100 / expectedSize);
                                    if (pct != lastPct) { lastPct = pct; progress.Report(pct); }
                                }
                            }
                            sha.TransformFinalBlock(buf, 0, 0);
                            if (expectedSize > 0 && total != expectedSize) throw new LauncherException("Err_SizeMismatch", "size " + total + " != " + expectedSize);
                            if (!Sha256Util.Equal(Sha256Util.Hex(sha.Hash), expectedSha256)) throw new LauncherException("Err_HashMismatch", "sha256 mismatch");
                        }
                    }
                }
                if (File.Exists(dest)) File.Delete(dest);
                File.Move(part, dest);
            }
            catch (OperationCanceledException) { TryDelete(part); throw; }
            catch (LauncherException) { TryDelete(part); throw; }
            catch (HttpRequestException ex) { TryDelete(part); throw new LauncherException("Err_Network", ex.Message, ex); }
            catch (WebException ex) { TryDelete(part); throw new LauncherException("Err_Network", ex.Message, ex); }
            catch (IOException ex) { TryDelete(part); throw new LauncherException("Err_Io", ex.Message, ex); }
        }

        static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }
    }

    public class BackupResult { public string Folder; public int FileCount; }

    public static class BackupService
    {
        const string ManifestName = "backup-manifest.txt";

        public static string NewBackupFolder(string label)
        {
            string f = Path.Combine(AppPaths.BackupsDir, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + label);
            Directory.CreateDirectory(Path.Combine(f, "files"));
            return f;
        }

        /// <summary>Copies the listed relative files (if present) and records which ones existed.</summary>
        public static BackupResult BackupFiles(string gameDir, IEnumerable<string> relativePaths, string backupDir)
        {
            var sb = new StringBuilder(); int n = 0;
            foreach (string rel in relativePaths)
            {
                string src = Path.Combine(gameDir, rel);
                bool existed = File.Exists(src);
                if (existed)
                {
                    string dst = Path.Combine(backupDir, "files", rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    File.Copy(src, dst, true); n++;
                }
                sb.Append(rel).Append('\t').Append(existed ? "1" : "0").Append('\n');
            }
            File.WriteAllText(Path.Combine(backupDir, ManifestName), sb.ToString(), new UTF8Encoding(false));
            return new BackupResult { Folder = backupDir, FileCount = n };
        }

        /// <summary>Top-level exe/dll/ini/cfg files, with a size cap. Used before running a vendor installer.</summary>
        public static BackupResult BackupRootFiles(string gameDir, string backupDir)
        {
            var rels = new List<string>(); long total = 0;
            foreach (string f in Directory.GetFiles(gameDir, "*", SearchOption.TopDirectoryOnly))
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext != ".exe" && ext != ".dll" && ext != ".ini" && ext != ".cfg") continue;
                total += new FileInfo(f).Length;
                if (total > 300L * 1024 * 1024) throw new LauncherException("Err_BackupTooBig", "root files exceed 300 MB");
                rels.Add(Path.GetFileName(f));
            }
            return BackupFiles(gameDir, rels, backupDir);
        }

        public static void Restore(string gameDir, string backupDir)
        {
            string mf = Path.Combine(backupDir, ManifestName);
            if (!File.Exists(mf)) throw new LauncherException("Err_NoBackup", "manifest missing");
            foreach (string line in File.ReadAllLines(mf))
            {
                string[] p = line.Split('\t');
                if (p.Length != 2) continue;
                string target = SafeTarget(gameDir, p[0]);
                if (p[1] == "1") File.Copy(Path.Combine(backupDir, "files", p[0]), target, true);
                else if (File.Exists(target)) File.Delete(target);
            }
        }

        public static string LatestBackup()
        {
            try
            {
                string[] dirs = Directory.GetDirectories(AppPaths.BackupsDir);
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                for (int i = dirs.Length - 1; i >= 0; i--)
                    if (File.Exists(Path.Combine(dirs[i], ManifestName))) return dirs[i];
            }
            catch { }
            return null;
        }

        /// <summary>Resolves a relative path inside gameDir. Throws if it would escape the folder.</summary>
        public static string SafeTarget(string gameDir, string relative)
        {
            string root = Path.GetFullPath(gameDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(Path.Combine(root, relative));
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new LauncherException("Err_UnsafePath", "path escapes game folder: " + relative);
            return full;
        }
    }

    public static class PatchInstaller
    {
        public const int ExitOk = 0, ExitHash = 10, ExitUnsafe = 11, ExitIo = 12, ExitOther = 13, ExitAccess = 14;

        /// <summary>
        /// Applies a verified zip into the game folder. Backs up every file it will replace first,
        /// and rolls back if anything fails midway.
        /// </summary>
        public static int ApplyZip(string zipPath, string expectedSha256, string gameDir, string backupDir, out int filesWritten)
        {
            filesWritten = 0;
            var written = new List<string>();
            try
            {
                if (!Sha256Util.Equal(Sha256Util.HashFile(zipPath), expectedSha256)) return ExitHash;

                using (var zip = ZipFile.OpenRead(zipPath))
                {
                    var plan = new List<KeyValuePair<ZipArchiveEntry, string>>();
                    foreach (var e in zip.Entries)
                    {
                        if (string.IsNullOrEmpty(e.Name)) continue;                // folder entry
                        plan.Add(new KeyValuePair<ZipArchiveEntry, string>(e, BackupService.SafeTarget(gameDir, e.FullName.Replace('/', '\\'))));
                    }
                    var rels = new List<string>();
                    foreach (var kv in plan) rels.Add(kv.Key.FullName.Replace('/', '\\'));
                    BackupService.BackupFiles(gameDir, rels, backupDir);

                    try
                    {
                        foreach (var kv in plan)
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(kv.Value));
                            string tmp = kv.Value + ".arena-new";
                            using (var s = kv.Key.Open())
                            using (var d = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                                s.CopyTo(d);
                            if (File.Exists(kv.Value)) File.Delete(kv.Value);
                            File.Move(tmp, kv.Value);
                            written.Add(kv.Value); filesWritten++;
                        }
                    }
                    catch
                    {
                        try { BackupService.Restore(gameDir, backupDir); } catch (Exception rex) { Logger.Error("rollback failed", rex); }
                        throw;
                    }
                }
                return ExitOk;
            }
            catch (LauncherException ex) { Logger.Error("apply zip", ex); return ex.Key == "Err_UnsafePath" ? ExitUnsafe : ExitOther; }
            catch (UnauthorizedAccessException ex) { Logger.Error("apply zip: access denied", ex); return ExitAccess; }
            catch (IOException ex) { Logger.Error("apply zip io", ex); return ExitIo; }
            catch (Exception ex) { Logger.Error("apply zip", ex); return ExitOther; }
        }
    }

    public static class Elevation
    {
        public static bool IsAdmin()
        {
            using (var id = System.Security.Principal.WindowsIdentity.GetCurrent())
                return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }

        /// <summary>Runs a program elevated (UAC prompt). Returns exit code, or -1 if the user declined UAC.</summary>
        public static async Task<int> RunElevatedAsync(string file, string args, string workDir)
        {
            return await Task.Run(() =>
            {
                try
                {
                    var psi = new ProcessStartInfo(file, args) { UseShellExecute = true, Verb = "runas", WorkingDirectory = workDir ?? "" };
                    using (var p = Process.Start(psi)) { p.WaitForExit(); return p.ExitCode; }
                }
                catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return -1; }
            }).ConfigureAwait(false);
        }


        /// <summary>Starts a program elevated without waiting for it. Returns 0, or -1 if UAC was declined.</summary>
        public static async Task<int> RunElevatedNoWaitAsync(string file, string workDir)
        {
            return await Task.Run(() =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo(file) { UseShellExecute = true, Verb = "runas", WorkingDirectory = workDir ?? "" });
                    return 0;
                }
                catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return -1; }
            }).ConfigureAwait(false);
        }

        public static string Quote(string s) { return "\"" + (s ?? "").Replace("\"", "") + "\""; }
    }

    public enum PatchStage { Check, Download, Verify, Backup, Install, Recheck }
    public enum StageState { Pending, Active, Done, Failed }

    public class PatchRunResult
    {
        public bool Success;
        public bool Cancelled;
        public string ErrorKey;
        public object[] ErrorArgs = new object[0];
        public string BackupFolder;
        public PatchState StateAfter = PatchState.Unknown;
    }

    public interface IPatchUi
    {
        void StageChanged(PatchStage stage, StageState state);
        void Progress(double percent);
        void Log(string key, params object[] args);
        Task<bool> ConfirmInstallAsync(string patchName, string backupFolder, bool needsAdmin);
    }

    public static class PatchService
    {
        public static long FreeSpace(string path)
        {
            try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))).AvailableFreeSpace; }
            catch { return -1; }
        }

        public static bool CanWrite(string folder)
        {
            try
            {
                string t = Path.Combine(folder, ".arena-write-test-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(t, "x"); File.Delete(t); return true;
            }
            catch { return false; }
        }

        public static async Task<PatchRunResult> RunAsync(GameInstallInfo game, PatchManifest manifest, PatchPackage pkg,
            IPatchUi ui, CancellationToken ct)
        {
            var res = new PatchRunResult();
            PatchStage stage = PatchStage.Check;
            string downloaded = null;
            try
            {
                string why;
                if (!PatchManifest.IsPackageValid(pkg, out why)) throw new LauncherException("Err_BadManifest", why);
                if (game == null || !game.IsValid) throw new LauncherException("Err_GameInvalid", "game invalid");

                // 1. checks: free space on both drives
                ui.StageChanged(stage, StageState.Active);
                long need = pkg.SizeBytes * 2 + pkg.ExtraFreeBytes;
                long freeDl = FreeSpace(AppPaths.DownloadsDir), freeGame = FreeSpace(game.Folder);
                if (freeDl >= 0 && freeDl < need) throw new LauncherException("Err_NoSpace", "download drive", need / (1024 * 1024));
                if (freeGame >= 0 && freeGame < need) throw new LauncherException("Err_NoSpace", "game drive", need / (1024 * 1024));
                ui.Log("Log_ChecksOk");
                ui.StageChanged(stage, StageState.Done);

                // 2. download + 3. verify (size and SHA256 are enforced inside the downloader)
                stage = PatchStage.Download; ui.StageChanged(stage, StageState.Active);
                downloaded = Path.Combine(AppPaths.DownloadsDir, "patch-" + pkg.Sha256.Substring(0, 12) + "." + pkg.Format);
                var prog = new Progress<double>(p => ui.Progress(p));
                await Downloader.DownloadVerifiedAsync(pkg.Url, downloaded, pkg.SizeBytes, pkg.Sha256, prog, ct).ConfigureAwait(false);
                ui.StageChanged(stage, StageState.Done);
                stage = PatchStage.Verify; ui.StageChanged(stage, StageState.Active);
                ui.Log("Log_HashOk");
                ui.StageChanged(stage, StageState.Done);

                // user approval before any game file is touched
                string backupDir = BackupService.NewBackupFolder("patch-" + manifest.PatchLevel);
                bool needsAdmin = pkg.Format == "exe" || !CanWrite(game.Folder);
                if (!await ui.ConfirmInstallAsync(manifest.PatchName, backupDir, needsAdmin).ConfigureAwait(false))
                { res.Cancelled = true; return res; }

                // 4. backup (zip backup happens inside ApplyZip; exe installers get a root-files backup)
                stage = PatchStage.Backup; ui.StageChanged(stage, StageState.Active);
                if (pkg.Format == "exe") BackupService.BackupRootFiles(game.Folder, backupDir);
                res.BackupFolder = backupDir;
                ui.Log("Log_BackupAt", backupDir);
                ui.StageChanged(stage, StageState.Done);

                // 5. install
                stage = PatchStage.Install; ui.StageChanged(stage, StageState.Active);
                ct.ThrowIfCancellationRequested();
                if (pkg.Format == "zip")
                {
                    int count; int code;
                    if (CanWrite(game.Folder)) code = PatchInstaller.ApplyZip(downloaded, pkg.Sha256, game.Folder, backupDir, out count);
                    else
                    {
                        string self = Process.GetCurrentProcess().MainModule.FileName;
                        string args = "--apply-zip " + Elevation.Quote(downloaded) + " " + pkg.Sha256 + " " + Elevation.Quote(game.Folder) + " " + Elevation.Quote(backupDir);
                        code = await Elevation.RunElevatedAsync(self, args, AppPaths.ExeDir).ConfigureAwait(false);
                        if (code == -1) throw new LauncherException("Err_UacDeclined", "uac declined");
                    }
                    if (code != PatchInstaller.ExitOk) throw new LauncherException(ErrorForExit(code), "apply exit " + code, code);
                }
                else
                {
                    int code = await Elevation.RunElevatedAsync(downloaded, pkg.InstallerArgs ?? "", game.Folder).ConfigureAwait(false);
                    if (code == -1) throw new LauncherException("Err_UacDeclined", "uac declined");
                    if (code != 0)
                    {
                        try { BackupService.Restore(game.Folder, backupDir); ui.Log("Log_Restored"); } catch (Exception rex) { Logger.Error("restore", rex); }
                        throw new LauncherException("Err_InstallerExit", "installer exit " + code, code);
                    }
                }
                ui.StageChanged(stage, StageState.Done);

                // 6. verify result
                stage = PatchStage.Recheck; ui.StageChanged(stage, StageState.Active);
                var after = GameValidator.Validate(game.Folder);
                if (!after.IsValid) throw new LauncherException("Err_RecheckFailed", "game invalid after install");
                res.StateAfter = manifest.PatchedExeSha256.Count == 0
                    ? PatchState.Unknown
                    : await PatchDetector.DetectAsync(after, manifest, new AppSettings()).ConfigureAwait(false);
                if (manifest.PatchedExeSha256.Count > 0 && res.StateAfter != PatchState.Patched)
                    throw new LauncherException("Err_RecheckMismatch", "exe hash not in patchedExeSha256");
                ui.StageChanged(stage, StageState.Done);
                res.Success = true;
            }
            catch (OperationCanceledException) { ui.StageChanged(stage, StageState.Failed); res.Cancelled = true; }
            catch (LauncherException ex)
            {
                Logger.Error("patch failed at " + stage, ex);
                ui.StageChanged(stage, StageState.Failed); res.ErrorKey = ex.Key; res.ErrorArgs = ex.Args;
            }
            catch (Exception ex)
            {
                Logger.Error("patch failed at " + stage, ex);
                ui.StageChanged(stage, StageState.Failed); res.ErrorKey = "Err_Unknown";
            }
            return res;
        }

        static string ErrorForExit(int code)
        {
            switch (code)
            {
                case PatchInstaller.ExitHash: return "Err_HashMismatch";
                case PatchInstaller.ExitUnsafe: return "Err_UnsafePath";
                case PatchInstaller.ExitAccess: return "Err_AccessDenied";
                case PatchInstaller.ExitIo: return "Err_Io";
                default: return "Err_Unknown";
            }
        }
    }
}
