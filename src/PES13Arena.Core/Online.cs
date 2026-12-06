using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PES13Arena.Core
{
    public enum HostsEntryState { Present, Missing, Conflict }

    public class HostsCheckItem
    {
        public string Ip, Host;
        public HostsEntryState State;
        public string FoundIp;       // set when State == Conflict
    }

    public static class HostsService
    {
        public static string HostsPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc\hosts"); }
        }

        /// <summary>Parses active (non-comment) lines into ip + host pairs.</summary>
        public static List<KeyValuePair<string, string>> Parse(string text)
        {
            var r = new List<KeyValuePair<string, string>>();
            if (text == null) return r;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw;
                int hash = line.IndexOf('#'); if (hash >= 0) line = line.Substring(0, hash);
                string[] parts = line.Split(new[] { ' ', '\t', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 1; i < parts.Length; i++) r.Add(new KeyValuePair<string, string>(parts[0], parts[i]));
            }
            return r;
        }

        public static List<HostsCheckItem> Evaluate(string hostsText, IEnumerable<HostsEntryConfig> expected)
        {
            var existing = Parse(hostsText); var result = new List<HostsCheckItem>();
            foreach (var e in expected)
            {
                if (e == null || string.IsNullOrWhiteSpace(e.Ip) || string.IsNullOrWhiteSpace(e.Host)) continue;
                var item = new HostsCheckItem { Ip = e.Ip.Trim(), Host = e.Host.Trim(), State = HostsEntryState.Missing };
                foreach (var kv in existing)
                {
                    if (!string.Equals(kv.Value, item.Host, StringComparison.OrdinalIgnoreCase)) continue;
                    if (kv.Key == item.Ip) { item.State = HostsEntryState.Present; break; }
                    item.State = HostsEntryState.Conflict; item.FoundIp = kv.Key;
                }
                result.Add(item);
            }
            return result;
        }

        public static List<HostsCheckItem> CheckFile(ArenaConfig cfg)
        {
            string text = "";
            try { text = File.ReadAllText(HostsPath); } catch (Exception ex) { Logger.Warn("hosts read: " + ex.Message); }
            return Evaluate(text, cfg.HostsEntries);
        }

        public static string BuildLines(IEnumerable<HostsEntryConfig> entries)
        {
            var sb = new StringBuilder();
            foreach (var e in entries) if (e != null && !string.IsNullOrWhiteSpace(e.Ip) && !string.IsNullOrWhiteSpace(e.Host))
                    sb.Append(e.Ip.Trim()).Append('\t').Append(e.Host.Trim()).Append(Environment.NewLine);
            return sb.ToString();
        }

        /// <summary>Copies the current hosts file into the launcher backup folder. Never edits hosts itself.</summary>
        public static string BackupHosts()
        {
            string dir = Path.Combine(AppPaths.BackupsDir, "hosts"); Directory.CreateDirectory(dir);
            string dst = Path.Combine(dir, "hosts-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak");
            File.Copy(HostsPath, dst, true);
            return dst;
        }

        /// <summary>Opens hosts in an elevated Notepad. The user edits and saves by hand, after the UAC prompt.</summary>
        public static void OpenInElevatedNotepad()
        {
            var psi = new ProcessStartInfo("notepad.exe", Elevation.Quote(HostsPath)) { UseShellExecute = true, Verb = "runas" };
            Process.Start(psi);
        }
    }

    public enum ProbeState { NotConfigured, Online, Offline, Error }

    public class ProbeResult
    {
        public ProbeState State;
        public long LatencyMs;
        public string DetailKey = "";
    }

    public enum StepState { Ok, Warn, Fail, Skipped }

    public class TroubleStep
    {
        public string Key;          // localisation key of the step name
        public StepState State;
        public string DetailKey;    // optional localisation key
        public string Raw = "";     // technical detail (host, port, error text)
    }

    public static class NetworkProbe
    {
        static HttpClient NewClient(int seconds)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(seconds) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
            return c;
        }

        public static async Task<ProbeResult> CheckServerAsync(ArenaConfig cfg, CancellationToken ct)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                if (!string.IsNullOrEmpty(cfg.ServerStatusUrl))
                {
                    using (var http = NewClient(8))
                    using (var resp = await http.GetAsync(cfg.ServerStatusUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                    {
                        bool ok = resp.IsSuccessStatusCode;
                        return new ProbeResult { State = ok ? ProbeState.Online : ProbeState.Offline, LatencyMs = sw.ElapsedMilliseconds, DetailKey = ok ? "" : "Probe_BadStatus" };
                    }
                }
                if (!string.IsNullOrEmpty(cfg.ServerHost) && cfg.ServerPort > 0 && cfg.ServerPort < 65536)
                {
                    bool ok = await TcpOpenAsync(cfg.ServerHost, cfg.ServerPort, 5000, ct).ConfigureAwait(false);
                    return new ProbeResult { State = ok ? ProbeState.Online : ProbeState.Offline, LatencyMs = sw.ElapsedMilliseconds, DetailKey = ok ? "" : "Probe_NoConnect" };
                }
                return new ProbeResult { State = ProbeState.NotConfigured };
            }
            catch (OperationCanceledException) { return new ProbeResult { State = ProbeState.Offline, DetailKey = "Probe_Timeout" }; }
            catch (HttpRequestException ex) { Logger.Warn("probe: " + ex.Message); return new ProbeResult { State = ProbeState.Offline, DetailKey = "Probe_NoConnect" }; }
            catch (Exception ex) { Logger.Error("probe", ex); return new ProbeResult { State = ProbeState.Error, DetailKey = "Probe_Error" }; }
        }

        public static async Task<bool> TcpOpenAsync(string host, int port, int timeoutMs, CancellationToken ct)
        {
            using (var tcp = new TcpClient())
            {
                var connect = tcp.ConnectAsync(host, port);
                var done = await Task.WhenAny(connect, Task.Delay(timeoutMs, ct)).ConfigureAwait(false);
                if (done != connect) return false;
                try { await connect.ConfigureAwait(false); } catch { return false; }
                return tcp.Connected;
            }
        }

        public static async Task<List<TroubleStep>> TroubleshootAsync(ArenaConfig cfg, GameInstallInfo game, CancellationToken ct)
        {
            var steps = new List<TroubleStep>();

            bool net = false;
            try { net = NetworkInterface.GetIsNetworkAvailable(); } catch { }
            steps.Add(new TroubleStep { Key = "Tr_Adapter", State = net ? StepState.Ok : StepState.Fail, DetailKey = net ? null : "Tr_AdapterFix" });

            steps.Add(new TroubleStep { Key = "Tr_Game", State = game != null && game.IsValid ? StepState.Ok : StepState.Fail, DetailKey = game != null && game.IsValid ? null : "Tr_GameFix" });

            bool hasHost = !string.IsNullOrEmpty(cfg.ServerHost);
            if (!hasHost && string.IsNullOrEmpty(cfg.ServerStatusUrl))
            {
                steps.Add(new TroubleStep { Key = "Tr_Dns", State = StepState.Skipped, DetailKey = "Tr_NotConfigured" });
                steps.Add(new TroubleStep { Key = "Tr_Port", State = StepState.Skipped, DetailKey = "Tr_NotConfigured" });
            }
            else
            {
                string host = hasHost ? cfg.ServerHost : new Uri(cfg.ServerStatusUrl).Host;
                try
                {
                    var addrs = await Dns.GetHostAddressesAsync(host).ConfigureAwait(false);
                    steps.Add(new TroubleStep { Key = "Tr_Dns", State = addrs.Length > 0 ? StepState.Ok : StepState.Fail, Raw = host });
                }
                catch (Exception ex) { Logger.Warn("dns: " + ex.Message); steps.Add(new TroubleStep { Key = "Tr_Dns", State = StepState.Fail, DetailKey = "Tr_DnsFix", Raw = host }); }

                if (cfg.ServerPort > 0)
                {
                    bool open = await TcpOpenAsync(host, cfg.ServerPort, 5000, ct).ConfigureAwait(false);
                    steps.Add(new TroubleStep { Key = "Tr_Port", State = open ? StepState.Ok : StepState.Fail, DetailKey = open ? null : "Tr_PortFix", Raw = host + ":" + cfg.ServerPort });
                }
                else steps.Add(new TroubleStep { Key = "Tr_Port", State = StepState.Skipped, DetailKey = "Tr_NotConfigured" });
            }

            if (cfg.HostsEntries.Count == 0) steps.Add(new TroubleStep { Key = "Tr_Hosts", State = StepState.Skipped, DetailKey = "Tr_NotConfigured" });
            else
            {
                var items = HostsService.CheckFile(cfg);
                bool allOk = items.Count > 0 && items.TrueForAll(i => i.State == HostsEntryState.Present);
                steps.Add(new TroubleStep { Key = "Tr_Hosts", State = allOk ? StepState.Ok : StepState.Warn, DetailKey = allOk ? null : "Tr_HostsFix" });
            }
            return steps;
        }
    }

    public enum UpdateCheckState { NotConfigured, UpToDate, Available, Error }

    public class UpdateCheckResult
    {
        public UpdateCheckState State;
        public string Version = "";
        public string DownloadUrl = "";
    }

    [System.Runtime.Serialization.DataContract]
    class UpdateInfoDto
    {
        [System.Runtime.Serialization.DataMember(Name = "version")] public string Version { get; set; }
        [System.Runtime.Serialization.DataMember(Name = "downloadPageUrl")] public string DownloadPageUrl { get; set; }
    }

    public static class LauncherUpdateChecker
    {
        /// <summary>Only reports a newer version and a page to open. It never replaces the EXE by itself.</summary>
        public static async Task<UpdateCheckResult> CheckAsync(ArenaConfig cfg, CancellationToken ct)
        {
            if (!UrlRules.IsHttps(cfg.LauncherUpdateUrl)) return new UpdateCheckResult { State = UpdateCheckState.NotConfigured };
            try
            {
                using (var http = NewClient())
                {
                    string text = await http.GetStringAsync(cfg.LauncherUpdateUrl).ConfigureAwait(false);
                    var dto = Json.Read<UpdateInfoDto>(text);
                    Version remote;
                    if (dto == null || !Version.TryParse(dto.Version, out remote)) return new UpdateCheckResult { State = UpdateCheckState.Error };
                    string page = UrlRules.IsHttps(dto.DownloadPageUrl) ? dto.DownloadPageUrl : "";
                    return new UpdateCheckResult
                    {
                        State = remote > AppInfo.Version ? UpdateCheckState.Available : UpdateCheckState.UpToDate,
                        Version = remote.ToString(), DownloadUrl = page
                    };
                }
            }
            catch (Exception ex) { Logger.Warn("launcher update check: " + ex.Message); return new UpdateCheckResult { State = UpdateCheckState.Error }; }
        }

        static HttpClient NewClient()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
            return c;
        }
    }
}
