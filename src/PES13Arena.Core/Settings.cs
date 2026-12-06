using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;

namespace PES13Arena.Core
{
    [DataContract]
    public class AppSettings
    {
        [DataMember(Name = "theme")] public string Theme { get; set; }                 // dark | light
        [DataMember(Name = "language")] public string Language { get; set; }           // fa | en
        [DataMember(Name = "gamePath")] public string GamePath { get; set; }
        [DataMember(Name = "installType")] public string InstallType { get; set; }     // unknown | retail | digital
        [DataMember(Name = "reduceEffects")] public bool ReduceEffects { get; set; }
        [DataMember(Name = "autoCheckLauncherUpdate")] public bool AutoCheckLauncherUpdate { get; set; }
        [DataMember(Name = "lastCheckUtc")] public string LastCheckUtc { get; set; }
        [DataMember(Name = "userTrustedPatchedExeSha256")] public string UserTrustedPatchedExeSha256 { get; set; }
        [DataMember(Name = "firstRunDone")] public bool FirstRunDone { get; set; }

        public AppSettings() { SetDefaults(); }
        [OnDeserializing] void OnDeserializing(StreamingContext c) { SetDefaults(); }

        void SetDefaults()
        {
            Theme = "dark"; Language = "fa"; GamePath = ""; InstallType = "unknown";
            ReduceEffects = false; AutoCheckLauncherUpdate = false; LastCheckUtc = ""; UserTrustedPatchedExeSha256 = ""; FirstRunDone = false;
        }

        public void Normalize()
        {
            if (Theme != "dark" && Theme != "light") Theme = "dark";
            if (Language != "fa" && Language != "en") Language = "fa";
            if (InstallType != "retail" && InstallType != "digital") InstallType = "unknown";
            if (GamePath == null) GamePath = "";
        }
    }

    public static class SettingsStore
    {
        public static AppSettings Load()
        {
            string path = AppPaths.SettingsFile;
            try
            {
                if (!File.Exists(path)) return new AppSettings();
                var s = Json.Read<AppSettings>(File.ReadAllText(path));
                if (s == null) return new AppSettings();
                s.Normalize();
                return s;
            }
            catch (Exception ex)
            {
                Logger.Error("settings unreadable, using defaults", ex);
                try { File.Copy(path, path + ".bad", true); } catch { }
                return new AppSettings();
            }
        }

        public static bool Save(AppSettings s)
        {
            try { s.Normalize(); Json.AtomicWrite(AppPaths.SettingsFile, Json.Write(s)); return true; }
            catch (Exception ex) { Logger.Error("settings save failed", ex); return false; }
        }
    }

    [DataContract]
    public class HostsEntryConfig
    {
        [DataMember(Name = "ip")] public string Ip { get; set; }
        [DataMember(Name = "host")] public string Host { get; set; }
    }

    [DataContract]
    public class PatchPackage
    {
        [DataMember(Name = "installType")] public string InstallType { get; set; }   // retail | digital | any
        [DataMember(Name = "url")] public string Url { get; set; }
        [DataMember(Name = "sha256")] public string Sha256 { get; set; }
        [DataMember(Name = "sizeBytes")] public long SizeBytes { get; set; }
        [DataMember(Name = "format")] public string Format { get; set; }             // zip | exe
        [DataMember(Name = "installerArgs")] public string InstallerArgs { get; set; }
        [DataMember(Name = "extraFreeBytes")] public long ExtraFreeBytes { get; set; }
    }

    [DataContract]
    public class PatchManifest
    {
        [DataMember(Name = "patchName")] public string PatchName { get; set; }
        [DataMember(Name = "patchLevel")] public string PatchLevel { get; set; }
        [DataMember(Name = "sourcePageUrl")] public string SourcePageUrl { get; set; }
        [DataMember(Name = "packages")] public List<PatchPackage> Packages { get; set; }
        [DataMember(Name = "patchedExeSha256")] public List<string> PatchedExeSha256 { get; set; }
        [DataMember(Name = "unpatchedExeSha256")] public List<string> UnpatchedExeSha256 { get; set; }

        public PatchManifest() { SetDefaults(); }
        [OnDeserializing] void OnDeserializing(StreamingContext c) { SetDefaults(); }
        void SetDefaults()
        {
            PatchName = "PES 2013 Patch 1.04"; PatchLevel = "1.04"; SourcePageUrl = "";
            Packages = new List<PatchPackage>(); PatchedExeSha256 = new List<string>(); UnpatchedExeSha256 = new List<string>();
        }

        /// <summary>A package is usable only when every safety field is present and valid.</summary>
        public static bool IsPackageValid(PatchPackage p, out string reason)
        {
            reason = null;
            if (p == null) { reason = "null"; return false; }
            if (!UrlRules.IsHttps(p.Url)) { reason = "url must be https"; return false; }
            if (!Sha256Util.IsValidHex(p.Sha256)) { reason = "sha256 invalid"; return false; }
            if (p.SizeBytes <= 0) { reason = "size missing"; return false; }
            if (p.Format != "zip" && p.Format != "exe") { reason = "format must be zip or exe"; return false; }
            if (p.InstallType != "retail" && p.InstallType != "digital" && p.InstallType != "any") { reason = "installType invalid"; return false; }
            return true;
        }

        public List<PatchPackage> ValidPackages()
        {
            var r = new List<PatchPackage>(); string why;
            foreach (var p in Packages) if (IsPackageValid(p, out why)) r.Add(p);
            return r;
        }
    }

    [DataContract]
    public class ArenaConfig
    {
        [DataMember(Name = "serverName")] public string ServerName { get; set; }
        [DataMember(Name = "officialWebsiteUrl")] public string OfficialWebsiteUrl { get; set; }
        [DataMember(Name = "connectionGuideUrl")] public string ConnectionGuideUrl { get; set; }
        [DataMember(Name = "serverStatusUrl")] public string ServerStatusUrl { get; set; }
        [DataMember(Name = "serverHost")] public string ServerHost { get; set; }
        [DataMember(Name = "serverPort")] public int ServerPort { get; set; }
        [DataMember(Name = "hostsEntries")] public List<HostsEntryConfig> HostsEntries { get; set; }
        [DataMember(Name = "launcherUpdateUrl")] public string LauncherUpdateUrl { get; set; }
        [DataMember(Name = "patch")] public PatchManifest Patch { get; set; }

        public ArenaConfig() { SetDefaults(); }
        [OnDeserializing] void OnDeserializing(StreamingContext c) { SetDefaults(); }
        void SetDefaults()
        {
            ServerName = "ThirteenServer"; OfficialWebsiteUrl = ""; ConnectionGuideUrl = ""; ServerStatusUrl = "";
            ServerHost = ""; ServerPort = 0; HostsEntries = new List<HostsEntryConfig>(); LauncherUpdateUrl = "";
            Patch = new PatchManifest();
        }
    }

    public static class ConfigLoader
    {
        /// <summary>Order: user data folder, then next to the EXE, then empty defaults. Nothing is invented.</summary>
        public static ArenaConfig Load(out string warning)
        {
            warning = null;
            string[] paths = { System.IO.Path.Combine(AppPaths.DataDir, "arena.config.json"), System.IO.Path.Combine(AppPaths.ExeDir, "arena.config.json") };
            foreach (string p in paths)
            {
                if (!File.Exists(p)) continue;
                try
                {
                    var c = Json.Read<ArenaConfig>(File.ReadAllText(p));
                    if (c != null) { Sanitize(c); return c; }
                }
                catch (Exception ex) { Logger.Error("config unreadable: " + p, ex); warning = "config"; }
            }
            return new ArenaConfig();
        }

        /// <summary>Drops any non-https URL instead of trusting it.</summary>
        public static void Sanitize(ArenaConfig c)
        {
            if (c.Patch == null) c.Patch = new PatchManifest();
            if (c.HostsEntries == null) c.HostsEntries = new List<HostsEntryConfig>();
            if (!UrlRules.IsHttps(c.OfficialWebsiteUrl)) c.OfficialWebsiteUrl = "";
            if (!UrlRules.IsHttps(c.ConnectionGuideUrl)) c.ConnectionGuideUrl = "";
            if (!UrlRules.IsHttps(c.ServerStatusUrl)) c.ServerStatusUrl = "";
            if (!UrlRules.IsHttps(c.LauncherUpdateUrl)) c.LauncherUpdateUrl = "";
            if (!UrlRules.IsHttps(c.Patch.SourcePageUrl)) c.Patch.SourcePageUrl = "";
            if (c.Patch.Packages == null) c.Patch.Packages = new List<PatchPackage>();
            if (c.Patch.PatchedExeSha256 == null) c.Patch.PatchedExeSha256 = new List<string>();
            if (c.Patch.UnpatchedExeSha256 == null) c.Patch.UnpatchedExeSha256 = new List<string>();
        }
    }
}
