using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PES13Arena.Core;

namespace PES13Arena.SelfTest
{
    /// <summary>Console tests for the non-UI logic. Run: PES13Arena.SelfTest.exe. Exit code 0 = all passed.</summary>
    static class Program
    {
        static int _pass, _fail;
        static readonly StringBuilder Report = new StringBuilder();
        static string _tmp;

        static void Check(string name, Func<bool> test)
        {
            bool ok;
            string note = "";
            try { ok = test(); }
            catch (Exception ex) { ok = false; note = " (" + ex.GetType().Name + ": " + ex.Message + ")"; }
            if (ok) _pass++; else _fail++;
            string line = (ok ? "PASS  " : "FAIL  ") + name + note;
            Console.WriteLine(line); Report.AppendLine(line);
        }

        static string Dir(string n) { string d = Path.Combine(_tmp, n); Directory.CreateDirectory(d); return d; }

        static void MakeFakeExe(string path, int size = 2 * 1024 * 1024, ushort machine = 0x014c, bool validPe = true)
        {
            var b = new byte[size];
            if (validPe)
            {
                b[0] = 0x4D; b[1] = 0x5A; b[0x3C] = 0x80;
                b[0x80] = (byte)'P'; b[0x81] = (byte)'E';
                b[0x84] = (byte)(machine & 0xFF); b[0x85] = (byte)(machine >> 8);
            }
            File.WriteAllBytes(path, b);
        }

        static string MakeZip(string zipPath, Dictionary<string, string> files)
        {
            if (File.Exists(zipPath)) File.Delete(zipPath);
            using (var z = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                foreach (var kv in files)
                {
                    var e = z.CreateEntry(kv.Key);
                    using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false))) w.Write(kv.Value);
                }
            return Sha256Util.HashFile(zipPath);
        }

        static int Main()
        {
            _tmp = Path.Combine(Path.GetTempPath(), "pes13arena-selftest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tmp);
            AppPaths.OverrideDataDir(Dir("data"));
            Console.WriteLine("PES13 Arena self-test  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "  v" + AppInfo.VersionString);

            // ---- hashing and url rules
            Check("SHA256 of 'abc' matches the known vector", () => Sha256Util.HashBytes(Encoding.ASCII.GetBytes("abc")) == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
            Check("SHA256 hex validation", () => Sha256Util.IsValidHex(new string('a', 64)) && !Sha256Util.IsValidHex("xyz") && !Sha256Util.IsValidHex(new string('g', 64)));
            Check("only https URLs are accepted", () => UrlRules.IsHttps("https://example.org/a") && !UrlRules.IsHttps("http://example.org/a") && !UrlRules.IsHttps("ftp://x/y") && !UrlRules.IsHttps("") && !UrlRules.IsHttps("file:///c:/x"));

            // ---- settings
            Check("settings round trip", () =>
            {
                var s = new AppSettings { Theme = "light", Language = "en", GamePath = @"D:\Games\PES 2013", ReduceEffects = true };
                if (!SettingsStore.Save(s)) return false;
                var r = SettingsStore.Load();
                return r.Theme == "light" && r.Language == "en" && r.GamePath == @"D:\Games\PES 2013" && r.ReduceEffects;
            });
            Check("settings: missing fields get defaults", () =>
            {
                File.WriteAllText(AppPaths.SettingsFile, "{\"theme\":\"light\"}");
                var r = SettingsStore.Load();
                return r.Theme == "light" && r.Language == "fa" && r.InstallType == "unknown";
            });
            Check("settings: corrupt file falls back to defaults and keeps a .bad copy", () =>
            {
                File.WriteAllText(AppPaths.SettingsFile, "{ not json");
                var r = SettingsStore.Load();
                return r.Theme == "dark" && r.Language == "fa" && File.Exists(AppPaths.SettingsFile + ".bad");
            });
            Check("settings: invalid values are normalised", () =>
            {
                File.WriteAllText(AppPaths.SettingsFile, "{\"theme\":\"pink\",\"language\":\"xx\",\"installType\":\"??\"}");
                var r = SettingsStore.Load();
                return r.Theme == "dark" && r.Language == "fa" && r.InstallType == "unknown";
            });

            // ---- config + manifest
            Check("config: non-https URLs are dropped", () =>
            {
                var c = new ArenaConfig { OfficialWebsiteUrl = "http://bad", ServerStatusUrl = "https://ok.example/s", LauncherUpdateUrl = "javascript:x" };
                c.Patch.SourcePageUrl = "http://bad2";
                ConfigLoader.Sanitize(c);
                return c.OfficialWebsiteUrl == "" && c.ServerStatusUrl == "https://ok.example/s" && c.LauncherUpdateUrl == "" && c.Patch.SourcePageUrl == "";
            });
            Check("config: JSON file is read from the data folder", () =>
            {
                File.WriteAllText(Path.Combine(AppPaths.DataDir, "arena.config.json"),
                    "{\"serverName\":\"X\",\"serverHost\":\"h.example\",\"serverPort\":1234,\"hostsEntries\":[{\"ip\":\"1.2.3.4\",\"host\":\"a.example\"}]}");
                string w; var c = ConfigLoader.Load(out w);
                File.Delete(Path.Combine(AppPaths.DataDir, "arena.config.json"));
                return c.ServerName == "X" && c.ServerPort == 1234 && c.HostsEntries.Count == 1 && c.Patch != null && c.Patch.Packages.Count == 0;
            });
            string good = new string('a', 64);
            Func<string, string, string, long, string, PatchPackage> pkg = (t, u, h, sz, f) => new PatchPackage { InstallType = t, Url = u, Sha256 = h, SizeBytes = sz, Format = f };
            Check("manifest: a complete https package is valid", () => { string r; return PatchManifest.IsPackageValid(pkg("retail", "https://x.example/p.zip", good, 10, "zip"), out r); });
            Check("manifest: http, bad hash, zero size, bad format, bad type are rejected", () =>
            {
                string r;
                return !PatchManifest.IsPackageValid(pkg("any", "http://x/p.zip", good, 10, "zip"), out r)
                    && !PatchManifest.IsPackageValid(pkg("any", "https://x/p.zip", "short", 10, "zip"), out r)
                    && !PatchManifest.IsPackageValid(pkg("any", "https://x/p.zip", good, 0, "zip"), out r)
                    && !PatchManifest.IsPackageValid(pkg("any", "https://x/p.zip", good, 10, "msi"), out r)
                    && !PatchManifest.IsPackageValid(pkg("mac", "https://x/p.zip", good, 10, "zip"), out r);
            });

            // ---- game detection
            string game = Dir("game1"); MakeFakeExe(Path.Combine(game, "pes2013.exe"));
            Check("game: valid 32-bit pes2013.exe is accepted (folder and exe path)", () =>
            {
                var a = GameValidator.Validate(game); var b = GameValidator.Validate(Path.Combine(game, "pes2013.exe"));
                return a.IsValid && a.Is32Bit && b.IsValid && b.Folder == game;
            });
            Check("game: empty path -> NotConfigured; missing folder -> FolderMissing", () =>
                GameValidator.Validate("").Status == GameStatus.NotConfigured && GameValidator.Validate(Path.Combine(_tmp, "nope")).Status == GameStatus.FolderMissing);
            Check("game: folder without exe -> ExeMissing", () => GameValidator.Validate(Dir("empty")).Status == GameStatus.ExeMissing);
            Check("game: too small file -> ExeInvalid", () => { string d = Dir("small"); File.WriteAllBytes(Path.Combine(d, "pes2013.exe"), new byte[100]); return GameValidator.Validate(d).Status == GameStatus.ExeInvalid; });
            Check("game: large file without PE header -> ExeInvalid", () => { string d = Dir("nope"); MakeFakeExe(Path.Combine(d, "pes2013.exe"), validPe: false); return GameValidator.Validate(d).Status == GameStatus.ExeInvalid; });
            Check("game: locator finds the game under a given root", () =>
            {
                string root = Dir("root"); string g = Path.Combine(root, "Games", "PES 2013"); Directory.CreateDirectory(g);
                MakeFakeExe(Path.Combine(g, "pes2013.exe"));
                var info = GameLocator.FindAsync("", new[] { root }).Result;
                return info.IsValid && string.Equals(info.Folder, g, StringComparison.OrdinalIgnoreCase);
            });
            Check("game: a saved valid path is preferred first", () =>
            {
                var c = GameLocator.Candidates(game, null); return c.Count > 0 && c[0] == game;
            });

            // ---- patch state detection
            Check("patch detection: patched / old / user-asserted / unknown", () =>
            {
                var info = GameValidator.Validate(game); string h = Sha256Util.HashFile(info.ExePath);
                var m = new PatchManifest(); var s = new AppSettings();
                if (PatchDetector.DetectAsync(info, m, s).Result != PatchState.Unknown) return false;
                m.PatchedExeSha256.Add(h.ToUpperInvariant());
                if (PatchDetector.DetectAsync(info, m, s).Result != PatchState.Patched) return false;
                m.PatchedExeSha256.Clear(); m.UnpatchedExeSha256.Add(h);
                if (PatchDetector.DetectAsync(info, m, s).Result != PatchState.NotPatched) return false;
                m.UnpatchedExeSha256.Clear(); s.UserTrustedPatchedExeSha256 = h;
                return PatchDetector.DetectAsync(info, m, s).Result == PatchState.PatchedUserAsserted;
            });

            // ---- hosts
            string hostsText = "# comment\n127.0.0.1 localhost\n10.0.0.5\tgood.example   alias.example # note\n10.0.0.9 moved.example\n";
            Check("hosts: parser ignores comments and reads aliases", () =>
            {
                var p = HostsService.Parse(hostsText);
                return p.Count == 4 && p[0].Value == "localhost" && p[2].Value == "alias.example";
            });
            Check("hosts: present / missing / conflict are told apart", () =>
            {
                var e = new List<HostsEntryConfig> {
                    new HostsEntryConfig { Ip = "10.0.0.5", Host = "good.example" },
                    new HostsEntryConfig { Ip = "1.1.1.1", Host = "absent.example" },
                    new HostsEntryConfig { Ip = "2.2.2.2", Host = "moved.example" } };
                var r = HostsService.Evaluate(hostsText, e);
                return r[0].State == HostsEntryState.Present && r[1].State == HostsEntryState.Missing && r[2].State == HostsEntryState.Conflict && r[2].FoundIp == "10.0.0.9";
            });
            Check("hosts: no configured entries -> nothing to check", () => HostsService.Evaluate(hostsText, new List<HostsEntryConfig>()).Count == 0);

            // ---- backup, zip install, rollback, zip-slip
            Check("path safety: traversal outside the game folder is rejected", () =>
            {
                try { BackupService.SafeTarget(game, @"..\evil.dll"); return false; } catch (LauncherException ex) { return ex.Key == "Err_UnsafePath"; }
            });
            Check("zip install: files written, originals backed up, restore works", () =>
            {
                string g = Dir("zipgame"); File.WriteAllText(Path.Combine(g, "a.txt"), "old-a");
                string zip = Path.Combine(_tmp, "ok.zip");
                string sha = MakeZip(zip, new Dictionary<string, string> { { "a.txt", "new-a" }, { "sub/b.txt", "new-b" } });
                string bk = Dir("bk1"); Directory.CreateDirectory(Path.Combine(bk, "files"));
                int n; int code = PatchInstaller.ApplyZip(zip, sha, g, bk, out n);
                if (code != PatchInstaller.ExitOk || n != 2) return false;
                if (File.ReadAllText(Path.Combine(g, "a.txt")) != "new-a" || File.ReadAllText(Path.Combine(g, "sub", "b.txt")) != "new-b") return false;
                BackupService.Restore(g, bk);
                return File.ReadAllText(Path.Combine(g, "a.txt")) == "old-a" && !File.Exists(Path.Combine(g, "sub", "b.txt"));
            });
            Check("zip install: wrong SHA256 is refused and nothing is touched", () =>
            {
                string g = Dir("zipgame2"); File.WriteAllText(Path.Combine(g, "a.txt"), "old");
                string zip = Path.Combine(_tmp, "ok2.zip"); MakeZip(zip, new Dictionary<string, string> { { "a.txt", "new" } });
                int n; int code = PatchInstaller.ApplyZip(zip, new string('0', 64), g, Dir("bk2"), out n);
                return code == PatchInstaller.ExitHash && File.ReadAllText(Path.Combine(g, "a.txt")) == "old";
            });
            Check("zip install: zip-slip entry is refused before any file is written", () =>
            {
                string g = Dir("zipgame3"); string zip = Path.Combine(_tmp, "slip.zip");
                string sha = MakeZip(zip, new Dictionary<string, string> { { "ok.txt", "x" }, { "../escaped.txt", "bad" } });
                int n; int code = PatchInstaller.ApplyZip(zip, sha, g, Dir("bk3"), out n);
                return code == PatchInstaller.ExitUnsafe && !File.Exists(Path.Combine(g, "ok.txt")) && !File.Exists(Path.Combine(_tmp, "escaped.txt"));
            });
            Check("zip install: failure midway rolls back earlier files", () =>
            {
                string g = Dir("zipgame4"); File.WriteAllText(Path.Combine(g, "first.txt"), "orig");
                Directory.CreateDirectory(Path.Combine(g, "second.txt"));            // a folder where a file must go -> write fails
                string zip = Path.Combine(_tmp, "fail.zip");
                string sha = MakeZip(zip, new Dictionary<string, string> { { "first.txt", "changed" }, { "second.txt", "x" } });
                int n; int code = PatchInstaller.ApplyZip(zip, sha, g, Dir("bk4"), out n);
                return code != PatchInstaller.ExitOk && File.ReadAllText(Path.Combine(g, "first.txt")) == "orig";
            });
            Check("backup: root files backup copies exe/dll/ini only", () =>
            {
                string g = Dir("rootbk"); File.WriteAllText(Path.Combine(g, "a.exe"), "1"); File.WriteAllText(Path.Combine(g, "b.dll"), "2"); File.WriteAllText(Path.Combine(g, "c.txt"), "3");
                string bk = Dir("bk5"); Directory.CreateDirectory(Path.Combine(bk, "files"));
                var r = BackupService.BackupRootFiles(g, bk);
                return r.FileCount == 2 && File.Exists(Path.Combine(bk, "files", "a.exe")) && !File.Exists(Path.Combine(bk, "files", "c.txt"));
            });

            // ---- network errors (no internet needed)
            Check("download: http URL is blocked", () =>
            {
                try { Downloader.DownloadVerifiedAsync("http://example.org/p.zip", Path.Combine(_tmp, "d.zip"), 10, good, null, CancellationToken.None).Wait(); return false; }
                catch (AggregateException ae) { var le = ae.InnerException as LauncherException; return le != null && le.Key == "Err_NotHttps"; }
            });
            Check("download: missing SHA256 is blocked", () =>
            {
                try { Downloader.DownloadVerifiedAsync("https://example.org/p.zip", Path.Combine(_tmp, "d.zip"), 10, "", null, CancellationToken.None).Wait(); return false; }
                catch (AggregateException ae) { var le = ae.InnerException as LauncherException; return le != null && le.Key == "Err_BadManifest"; }
            });
            Check("download: unreachable server gives a network error and leaves no partial file", () =>
            {
                string dest = Path.Combine(_tmp, "unreach.zip");
                try { Downloader.DownloadVerifiedAsync("https://127.0.0.1:1/p.zip", dest, 10, good, null, CancellationToken.None).Wait(); return false; }
                catch (AggregateException ae)
                {
                    var le = ae.InnerException as LauncherException;
                    return le != null && le.Key == "Err_Network" && !File.Exists(dest) && !File.Exists(dest + ".part");
                }
            });
            Check("patch service: invalid package is rejected before any network call", () =>
            {
                var ui = new NullUi();
                var info = GameValidator.Validate(game);
                var res = PatchService.RunAsync(info, new PatchManifest(), pkg("any", "http://x/p.zip", good, 10, "zip"), ui, CancellationToken.None).Result;
                return !res.Success && res.ErrorKey == "Err_BadManifest";
            });
            Check("patch service: invalid game is rejected", () =>
            {
                var res = PatchService.RunAsync(new GameInstallInfo(), new PatchManifest(), pkg("any", "https://x/p.zip", good, 10, "zip"), new NullUi(), CancellationToken.None).Result;
                return !res.Success && res.ErrorKey == "Err_GameInvalid";
            });
            Check("server probe: nothing configured -> NotConfigured (no invented data)", () => NetworkProbe.CheckServerAsync(new ArenaConfig(), CancellationToken.None).Result.State == ProbeState.NotConfigured);
            Check("server probe: open local port -> Online, closed port -> Offline", () =>
            {
                var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int port = ((IPEndPoint)l.LocalEndpoint).Port;
                var cfg = new ArenaConfig { ServerHost = "127.0.0.1", ServerPort = port };
                bool online = NetworkProbe.CheckServerAsync(cfg, CancellationToken.None).Result.State == ProbeState.Online;
                l.Stop();
                bool offline = NetworkProbe.CheckServerAsync(cfg, CancellationToken.None).Result.State == ProbeState.Offline;
                return online && offline;
            });
            Check("troubleshoot: unconfigured steps are Skipped, not faked", () =>
            {
                var steps = NetworkProbe.TroubleshootAsync(new ArenaConfig(), GameValidator.Validate(game), CancellationToken.None).Result;
                return steps.Exists(s => s.Key == "Tr_Dns" && s.State == StepState.Skipped) && steps.Exists(s => s.Key == "Tr_Game" && s.State == StepState.Ok);
            });
            Check("launcher update: not configured -> NotConfigured", () => LauncherUpdateChecker.CheckAsync(new ArenaConfig(), CancellationToken.None).Result.State == UpdateCheckState.NotConfigured);

            // ---- logging
            Check("logger writes a file and removes the user name", () =>
            {
                Logger.Info("selftest line for " + Environment.UserName);
                string f = Path.Combine(AppPaths.LogsDir, "launcher-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
                string text = File.ReadAllText(f);
                return text.Contains("selftest line") && (Environment.UserName.Length <= 2 || !text.Contains(Environment.UserName));
            });

            Console.WriteLine();
            Console.WriteLine("Result: " + _pass + " passed, " + _fail + " failed");
            Report.AppendLine("Result: " + _pass + " passed, " + _fail + " failed");
            try { File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest-report.txt"), Report.ToString(), new UTF8Encoding(false)); } catch { }
            try { Directory.Delete(_tmp, true); } catch { }
            return _fail == 0 ? 0 : 1;
        }

        sealed class NullUi : IPatchUi
        {
            public void StageChanged(PatchStage s, StageState st) { }
            public void Progress(double p) { }
            public void Log(string key, params object[] args) { }
            public Task<bool> ConfirmInstallAsync(string n, string b, bool a) { return Task.FromResult(false); }
        }
    }
}
