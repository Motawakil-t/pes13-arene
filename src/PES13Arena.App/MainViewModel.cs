using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using PES13Arena.Core;

namespace PES13Arena.UI
{
    public sealed class MainViewModel : ObservableObject
    {
        readonly AppSettings _settings;
        readonly ArenaConfig _config;
        GameInstallInfo _game = new GameInstallInfo();
        PatchState _patchState = PatchState.Unknown;
        ProbeResult _probe;
        List<HostsCheckItem> _hosts = new List<HostsCheckItem>();
        List<TroubleStep> _trouble = new List<TroubleStep>();
        UpdateCheckResult _update;
        DateTime? _lastCheck;
        CancellationTokenSource _patchCts;
        TaskCompletionSource<int> _dialogTcs;

        public Func<string> PickExe;     // set by the window: opens a file dialog

        public MainViewModel(AppSettings settings)
        {
            _settings = settings;
            string warn;
            _config = ConfigLoader.Load(out warn);

            DialogButtons = new ObservableCollection<DialogButton>();
            Steps = new ObservableCollection<StatusItem>();
            PatchLog = new ObservableCollection<string>();
            HostsItems = new ObservableCollection<StatusItem>();
            TroubleItems = new ObservableCollection<StatusItem>();
            foreach (PatchStage s in Enum.GetValues(typeof(PatchStage))) Steps.Add(new StatusItem { State = "pending" });
            AsyncCommand.OnError = ex => { var _ = ShowMessageAsync(Loc.Get("Dlg_ErrorTitle"), Loc.Get("Err_Unknown")); };

            NavigateCommand = new RelayCommand(p => CurrentPage = (string)p);
            ToggleThemeCommand = new RelayCommand(p => SetTheme(IsDark ? "light" : "dark"));
            DialogCommand = new RelayCommand(p => CloseDialog((int)p));
            PlayCommand = new AsyncCommand(p => PlayAsync(), p => CanPlay);
            RefreshCommand = new AsyncCommand(p => RefreshAsync());
            BrowseCommand = new AsyncCommand(p => BrowseAsync());
            AutoDetectCommand = new AsyncCommand(p => AutoDetectAsync());
            UpdatePatchCommand = new AsyncCommand(p => UpdatePatchAsync(), p => CanUpdatePatch);
            CancelPatchCommand = new RelayCommand(p => { if (_patchCts != null) _patchCts.Cancel(); }, p => PatchBusy);
            RestoreCommand = new AsyncCommand(p => RestoreAsync(), p => CanRestore);
            MarkPatchedCommand = new AsyncCommand(p => MarkPatchedAsync(), p => CanMarkPatched);
            OpenSourceCommand = new RelayCommand(p => OpenUrl(_config.Patch.SourcePageUrl), p => HasSourceUrl);
            CheckServerCommand = new AsyncCommand(p => RefreshAsync());
            OpenWebsiteCommand = new RelayCommand(p => OpenUrl(_config.OfficialWebsiteUrl), p => HasWebsite);
            OpenGuideCommand = new RelayCommand(p => OpenUrl(_config.ConnectionGuideUrl), p => HasGuide);
            OpenHostsCommand = new AsyncCommand(p => OpenHostsAsync());
            CopyHostsCommand = new RelayCommand(p => CopyHosts(), p => HasHostsItems);
            TroubleshootCommand = new AsyncCommand(p => TroubleshootAsync());
            CheckUpdateCommand = new AsyncCommand(p => CheckLauncherUpdateAsync());
            OpenLogsCommand = new RelayCommand(p => OpenFolder(AppPaths.LogsDir));
            OpenDataCommand = new RelayCommand(p => OpenFolder(AppPaths.DataDir));
            OpenUpdatePageCommand = new RelayCommand(p => OpenUrl(_update == null ? "" : _update.DownloadUrl), p => _update != null && !string.IsNullOrEmpty(_update.DownloadUrl));

            RefreshTexts();
        }

        // ---------- commands ----------
        public RelayCommand NavigateCommand { get; private set; }
        public RelayCommand ToggleThemeCommand { get; private set; }
        public RelayCommand DialogCommand { get; private set; }
        public AsyncCommand PlayCommand { get; private set; }
        public AsyncCommand RefreshCommand { get; private set; }
        public AsyncCommand BrowseCommand { get; private set; }
        public AsyncCommand AutoDetectCommand { get; private set; }
        public AsyncCommand UpdatePatchCommand { get; private set; }
        public RelayCommand CancelPatchCommand { get; private set; }
        public AsyncCommand RestoreCommand { get; private set; }
        public AsyncCommand MarkPatchedCommand { get; private set; }
        public RelayCommand OpenSourceCommand { get; private set; }
        public AsyncCommand CheckServerCommand { get; private set; }
        public RelayCommand OpenWebsiteCommand { get; private set; }
        public RelayCommand OpenGuideCommand { get; private set; }
        public AsyncCommand OpenHostsCommand { get; private set; }
        public RelayCommand CopyHostsCommand { get; private set; }
        public AsyncCommand TroubleshootCommand { get; private set; }
        public AsyncCommand CheckUpdateCommand { get; private set; }
        public RelayCommand OpenLogsCommand { get; private set; }
        public RelayCommand OpenDataCommand { get; private set; }
        public RelayCommand OpenUpdatePageCommand { get; private set; }

        // ---------- navigation, theme, language ----------
        string _currentPage = "home";
        public string CurrentPage { get { return _currentPage; } set { Set(ref _currentPage, value); } }

        public FlowDirection FlowDir { get { return _settings.Language == "fa" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight; } }

        public bool IsDark { get { return _settings.Theme == "dark"; } set { if (value) SetTheme("dark"); } }
        public bool IsLight { get { return _settings.Theme == "light"; } set { if (value) SetTheme("light"); } }
        public bool IsFa { get { return _settings.Language == "fa"; } set { if (value) SetLanguage("fa"); } }
        public bool IsEn { get { return _settings.Language == "en"; } set { if (value) SetLanguage("en"); } }

        void SetTheme(string theme)
        {
            if (_settings.Theme == theme) return;
            _settings.Theme = theme; ThemeManager.ApplyTheme(theme); SettingsStore.Save(_settings);
            Raise("IsDark"); Raise("IsLight");
        }

        void SetLanguage(string lang)
        {
            if (_settings.Language == lang) return;
            _settings.Language = lang; ThemeManager.ApplyLanguage(lang); SettingsStore.Save(_settings);
            Raise("IsFa"); Raise("IsEn"); Raise("FlowDir");
            RefreshTexts();
        }

        public bool ReduceEffects
        {
            get { return _settings.ReduceEffects; }
            set { if (_settings.ReduceEffects == value) return; _settings.ReduceEffects = value; ThemeManager.ApplyEffects(value); SettingsStore.Save(_settings); Raise(); }
        }

        public bool AutoCheckUpdate
        {
            get { return _settings.AutoCheckLauncherUpdate; }
            set { if (_settings.AutoCheckLauncherUpdate == value) return; _settings.AutoCheckLauncherUpdate = value; SettingsStore.Save(_settings); Raise(); }
        }

        public bool IsRetail { get { return _settings.InstallType == "retail"; } set { if (value) SetInstallType("retail"); } }
        public bool IsDigital { get { return _settings.InstallType == "digital"; } set { if (value) SetInstallType("digital"); } }
        void SetInstallType(string t) { _settings.InstallType = t; SettingsStore.Save(_settings); Raise("IsRetail"); Raise("IsDigital"); RefreshTexts(); }

        // ---------- bound text and state ----------
        string _gameText = "", _gameState = "unknown", _pathText = "", _patchText = "", _patchState2 = "unknown";
        string _serverText = "", _serverState = "unknown", _lastCheckText = "", _versionText = "", _playHint = "";
        string _overallText = "", _overallState = "unknown", _updateText = "", _hostsIntro = "", _hostsNotice = "";
        bool _canPlay, _isRefreshing, _troubleBusy;

        public string GameText { get { return _gameText; } private set { Set(ref _gameText, value); } }
        public string GameState { get { return _gameState; } private set { Set(ref _gameState, value); } }
        public string PathText { get { return _pathText; } private set { Set(ref _pathText, value); } }
        public string PatchText { get { return _patchText; } private set { Set(ref _patchText, value); } }
        public string PatchStateKey { get { return _patchState2; } private set { Set(ref _patchState2, value); } }
        public string ServerText { get { return _serverText; } private set { Set(ref _serverText, value); } }
        public string ServerState { get { return _serverState; } private set { Set(ref _serverState, value); } }
        public string LastCheckText { get { return _lastCheckText; } private set { Set(ref _lastCheckText, value); } }
        public string VersionText { get { return _versionText; } private set { Set(ref _versionText, value); } }
        public string PlayHint { get { return _playHint; } private set { Set(ref _playHint, value); } }
        public string OverallText { get { return _overallText; } private set { Set(ref _overallText, value); } }
        public string OverallState { get { return _overallState; } private set { Set(ref _overallState, value); } }
        public string UpdateText { get { return _updateText; } private set { Set(ref _updateText, value); } }
        public string HostsIntro { get { return _hostsIntro; } private set { Set(ref _hostsIntro, value); } }
        public string HostsNotice { get { return _hostsNotice; } private set { Set(ref _hostsNotice, value); } }
        public bool CanPlay { get { return _canPlay; } private set { Set(ref _canPlay, value); } }
        public bool IsRefreshing { get { return _isRefreshing; } private set { Set(ref _isRefreshing, value); } }
        public bool TroubleBusy { get { return _troubleBusy; } private set { Set(ref _troubleBusy, value); } }

        public bool HasWebsite { get { return !string.IsNullOrEmpty(_config.OfficialWebsiteUrl); } }
        public bool HasGuide { get { return !string.IsNullOrEmpty(_config.ConnectionGuideUrl); } }
        public bool HasSourceUrl { get { return !string.IsNullOrEmpty(_config.Patch.SourcePageUrl); } }
        public bool HasHostsItems { get { return HostsItems.Count > 0; } }
        public string ServerName { get { return _config.ServerName; } }
        public string PatchTitleLevel { get { return _config.Patch.PatchLevel; } }

        public ObservableCollection<StatusItem> HostsItems { get; private set; }
        public ObservableCollection<StatusItem> TroubleItems { get; private set; }

        // patch page
        bool _patchBusy, _canUpdate, _canMark, _canRestore;
        string _blockedText = "";
        double _patchProgress;
        public ObservableCollection<StatusItem> Steps { get; private set; }
        public ObservableCollection<string> PatchLog { get; private set; }
        public bool PatchBusy { get { return _patchBusy; } private set { Set(ref _patchBusy, value); Raise("PatchNotBusy"); } }
        public bool PatchNotBusy { get { return !_patchBusy; } }
        public bool CanUpdatePatch { get { return _canUpdate; } private set { Set(ref _canUpdate, value); } }
        public bool CanMarkPatched { get { return _canMark; } private set { Set(ref _canMark, value); } }
        public bool CanRestore { get { return _canRestore; } private set { Set(ref _canRestore, value); } }
        public string BlockedText { get { return _blockedText; } private set { Set(ref _blockedText, value); Raise("HasBlockedText"); } }
        public bool HasBlockedText { get { return !string.IsNullOrEmpty(_blockedText); } }
        public double PatchProgress { get { return _patchProgress; } set { Set(ref _patchProgress, value); } }
        public bool NeedsInstallType
        {
            get
            {
                bool anySpecific = false;
                foreach (var p in _config.Patch.ValidPackages()) if (p.InstallType != "any") anySpecific = true;
                return anySpecific;
            }
        }

        // dialog
        bool _dialogVisible; string _dialogTitle = "", _dialogMessage = "";
        public ObservableCollection<DialogButton> DialogButtons { get; private set; }
        public bool IsDialogVisible { get { return _dialogVisible; } private set { Set(ref _dialogVisible, value); } }
        public string DialogTitle { get { return _dialogTitle; } private set { Set(ref _dialogTitle, value); } }
        public string DialogMessage { get { return _dialogMessage; } private set { Set(ref _dialogMessage, value); } }

        public Task<int> ShowDialogAsync(string title, string message, params string[] buttons)
        {
            if (_dialogTcs != null) _dialogTcs.TrySetResult(-1);
            var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            _dialogTcs = tcs;
            DialogTitle = title; DialogMessage = message;
            DialogButtons.Clear();
            for (int i = 0; i < buttons.Length; i++) DialogButtons.Add(new DialogButton { Text = buttons[i], Index = i, IsPrimary = i == 0 });
            IsDialogVisible = true;
            return tcs.Task;
        }

        public Task ShowMessageAsync(string title, string message) { return ShowDialogAsync(title, message, Loc.Get("T_Ok")); }
        void CloseDialog(int index)
        {
            IsDialogVisible = false;
            var t = _dialogTcs; _dialogTcs = null;
            if (t != null) t.TrySetResult(index);
        }
        public void CancelDialog() { if (IsDialogVisible) CloseDialog(DialogButtons.Count - 1); }

        // ---------- texts ----------
        static string StateWord(string s) { return Loc.Get("State_" + s); }

        public void RefreshTexts()
        {
            VersionText = "v" + AppInfo.VersionString;

            GameState = _game.IsValid ? "ok" : "bad";
            GameText = _game.IsValid ? Loc.Get("Game_Ok") : Loc.Get("Game_" + _game.Status);
            PathText = !string.IsNullOrEmpty(_game.Folder) ? _game.Folder : (string.IsNullOrEmpty(_settings.GamePath) ? "—" : _settings.GamePath);
            CanPlay = _game.IsValid;
            PlayHint = _game.IsValid ? Loc.Get("Hero_Ready") : GameText + ". " + Loc.Get("Play_Blocked");

            string level = _config.Patch.PatchLevel;
            if (!_game.IsValid) { PatchText = "—"; PatchStateKey = "unknown"; }
            else switch (_patchState)
                {
                    case PatchState.Patched: PatchText = Loc.Format("Patch_Patched", level); PatchStateKey = "ok"; break;
                    case PatchState.PatchedUserAsserted: PatchText = Loc.Format("Patch_User", level); PatchStateKey = "ok"; break;
                    case PatchState.NotPatched: PatchText = Loc.Format("Patch_Old", level); PatchStateKey = "warn"; break;
                    default: PatchText = Loc.Get("Patch_Unknown"); PatchStateKey = "unknown"; break;
                }

            if (_probe == null) { ServerText = Loc.Get("Server_Checking"); ServerState = "unknown"; }
            else switch (_probe.State)
                {
                    case ProbeState.NotConfigured: ServerText = Loc.Get("Server_NotConfigured"); ServerState = "unknown"; break;
                    case ProbeState.Online: ServerText = Loc.Format("Server_Online", _probe.LatencyMs); ServerState = "ok"; break;
                    case ProbeState.Offline: ServerText = Loc.Get("Server_Offline") + (string.IsNullOrEmpty(_probe.DetailKey) ? "" : " · " + Loc.Get(_probe.DetailKey)); ServerState = "bad"; break;
                    default: ServerText = Loc.Get("Server_Error"); ServerState = "warn"; break;
                }

            LastCheckText = _lastCheck.HasValue ? _lastCheck.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : Loc.Get("LastCheck_Never");

            if (!_game.IsValid) { OverallState = "bad"; OverallText = Loc.Get("Overall_GameMissing"); }
            else if (_patchState == PatchState.NotPatched) { OverallState = "warn"; OverallText = Loc.Get("Overall_PatchNeeded"); }
            else if (_probe != null && _probe.State == ProbeState.Offline) { OverallState = "warn"; OverallText = Loc.Get("Overall_ServerOffline"); }
            else { OverallState = "ok"; OverallText = Loc.Get("Overall_Ready"); }

            // patch page
            var valid = _config.Patch.ValidPackages();
            BlockedText = "";
            bool can = false;
            if (_patchBusy) can = false;
            else if (!_game.IsValid) BlockedText = Loc.Get("Blocked_Game");
            else if (valid.Count == 0) BlockedText = Loc.Get("Blocked_NoPackage");
            else if (_patchState == PatchState.Patched || _patchState == PatchState.PatchedUserAsserted) BlockedText = Loc.Format("Blocked_Patched", level);
            else can = true;
            CanUpdatePatch = can;
            CanMarkPatched = _game.IsValid && !_patchBusy && (_patchState == PatchState.Unknown || _patchState == PatchState.NotPatched);
            CanRestore = _game.IsValid && !_patchBusy && BackupService.LatestBackup() != null;
            for (int i = 0; i < Steps.Count; i++) Steps[i].Text = Loc.Get("Step_" + ((PatchStage)i));
            Raise("NeedsInstallType");

            // online page
            HostsIntro = _config.HostsEntries.Count == 0 ? Loc.Get("Hosts_NoneConfigured") : Loc.Get("Hosts_Intro");
            HostsItems.Clear();
            foreach (var h in _hosts)
                HostsItems.Add(new StatusItem
                {
                    Text = h.Host + "  →  " + h.Ip,
                    State = h.State == HostsEntryState.Present ? "ok" : (h.State == HostsEntryState.Conflict ? "bad" : "warn"),
                    Detail = Loc.Get("Hosts_" + h.State) + (h.State == HostsEntryState.Conflict ? " (" + h.FoundIp + ")" : "")
                });
            Raise("HasHostsItems");
            RebuildTrouble();
            RefreshUpdateText();
        }

        void RebuildTrouble()
        {
            TroubleItems.Clear();
            foreach (var t in _trouble)
            {
                string st = t.State == StepState.Ok ? "ok" : (t.State == StepState.Warn ? "warn" : (t.State == StepState.Fail ? "bad" : "unknown"));
                string detail = (t.DetailKey != null ? Loc.Get(t.DetailKey) : "");
                if (!string.IsNullOrEmpty(t.Raw)) detail = (detail.Length > 0 ? detail + " " : "") + t.Raw;
                TroubleItems.Add(new StatusItem { Text = Loc.Get(t.Key), State = st, Detail = detail });
            }
        }

        void RefreshUpdateText()
        {
            if (_update == null) { UpdateText = ""; return; }
            switch (_update.State)
            {
                case UpdateCheckState.NotConfigured: UpdateText = Loc.Get("Upd_NotConfigured"); break;
                case UpdateCheckState.UpToDate: UpdateText = Loc.Get("Upd_UpToDate"); break;
                case UpdateCheckState.Available: UpdateText = Loc.Format("Upd_Available", _update.Version); break;
                default: UpdateText = Loc.Get("Upd_Error"); break;
            }
        }

        // ---------- actions ----------
        public async void StartAsync()
        {
            try
            {
                await RefreshAsync();
                if (_settings.AutoCheckLauncherUpdate) await CheckLauncherUpdateAsync();
            }
            catch (Exception ex) { Logger.Error("startup refresh", ex); }
        }

        async Task RefreshAsync()
        {
            IsRefreshing = true; _probe = null; RefreshTexts();
            try
            {
                string saved = _settings.GamePath;
                _game = string.IsNullOrEmpty(saved)
                    ? await GameLocator.FindAsync("")
                    : await Task.Run(() => GameValidator.Validate(saved));
                if (_game.IsValid && _game.Folder != _settings.GamePath) { _settings.GamePath = _game.Folder; SettingsStore.Save(_settings); }
                RefreshTexts();

                _patchState = await PatchDetector.DetectAsync(_game, _config.Patch, _settings);
                var hostsTask = Task.Run(() => HostsService.CheckFile(_config));
                _probe = await NetworkProbe.CheckServerAsync(_config, CancellationToken.None);
                _hosts = await hostsTask;
                _lastCheck = DateTime.Now;
                _settings.LastCheckUtc = DateTime.UtcNow.ToString("o"); SettingsStore.Save(_settings);
            }
            finally { IsRefreshing = false; RefreshTexts(); }
        }

        async Task PlayAsync()
        {
            if (!_game.IsValid) return;
            try
            {
                var psi = new ProcessStartInfo(_game.ExePath) { WorkingDirectory = _game.Folder, UseShellExecute = true };
                Process.Start(psi);
                Logger.Info("game started");
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 740)
            {
                // The game asks for administrator rights. The user is prompted by Windows; the exe itself is untouched.
                int code = await Elevation.RunElevatedNoWaitAsync(_game.ExePath, _game.Folder);
                if (code == -1) await ShowMessageAsync(Loc.Get("Dlg_ErrorTitle"), Loc.Get("Err_UacDeclined"));
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { }
            catch (Exception ex)
            {
                Logger.Error("play failed", ex);
                await ShowMessageAsync(Loc.Get("Dlg_ErrorTitle"), Loc.Get("Dlg_PlayFailed"));
            }
        }

        async Task BrowseAsync()
        {
            string p = PickExe == null ? null : PickExe();
            if (string.IsNullOrEmpty(p)) return;
            var info = await Task.Run(() => GameValidator.Validate(p));
            if (!info.IsValid) { await ShowMessageAsync(Loc.Get("Dlg_ErrorTitle"), Loc.Get("Game_" + info.Status)); return; }
            _settings.GamePath = info.Folder; SettingsStore.Save(_settings);
            await RefreshAsync();
        }

        async Task AutoDetectAsync()
        {
            var info = await GameLocator.FindAsync("");
            if (!info.IsValid) { await ShowMessageAsync(Loc.Get("Dlg_ErrorTitle"), Loc.Get("Game_NotConfigured")); return; }
            _settings.GamePath = info.Folder; SettingsStore.Save(_settings);
            await RefreshAsync();
        }

        async Task UpdatePatchAsync()
        {
            var valid = _config.Patch.ValidPackages();
            if (valid.Count == 0 || !_game.IsValid) return;

            if (NeedsInstallType && _settings.InstallType == "unknown")
            {
                int pick = await ShowDialogAsync(Loc.Get("Dlg_InstallTypeTitle"), Loc.Get("Dlg_InstallTypeMsg"), Loc.Get("T_Retail"), Loc.Get("T_Digital"), Loc.Get("T_Cancel"));
                if (pick != 0 && pick != 1) return;
                SetInstallType(pick == 0 ? "retail" : "digital");
            }
            PatchPackage pkg = valid.Find(p => p.InstallType == _settings.InstallType) ?? valid.Find(p => p.InstallType == "any");
            if (pkg == null) { await ShowMessageAsync(Loc.Get("Dlg_ErrorTitle"), Loc.Get("Blocked_NoPackage")); return; }

            foreach (var s in Steps) s.State = "pending";
            PatchLog.Clear(); PatchProgress = 0;
            PatchBusy = true; RefreshTexts();
            _patchCts = new CancellationTokenSource();
            AddLog(Loc.Get("Log_Started"));

            PatchRunResult result;
            try { result = await PatchService.RunAsync(_game, _config.Patch, pkg, new PatchUiBridge(this), _patchCts.Token); }
            finally { PatchBusy = false; }

            if (result.Success)
            {
                _patchState = await PatchDetector.DetectAsync(GameValidator.Validate(_game.Folder), _config.Patch, _settings);
                _game = GameValidator.Validate(_game.Folder);
                RefreshTexts();
                AddLog(Loc.Get("Dlg_DoneMsg"));
                await ShowMessageAsync(Loc.Get("Dlg_DoneTitle"), Loc.Format("Dlg_DoneMsg2", result.BackupFolder));
            }
            else if (result.Cancelled) { AddLog(Loc.Get("Log_Cancelled")); RefreshTexts(); }
            else
            {
                RefreshTexts();
                string msg = Loc.Format(result.ErrorKey ?? "Err_Unknown", result.ErrorArgs);
                AddLog(msg);
                await ShowMessageAsync(Loc.Get("Dlg_FailedTitle"), msg + "\n\n" + Loc.Get("Dlg_FailedHint"));
            }
        }

        async Task RestoreAsync()
        {
            string latest = BackupService.LatestBackup();
            if (latest == null) { await ShowMessageAsync(Loc.Get("Dlg_ErrorTitle"), Loc.Get("Err_NoBackup")); return; }
            int ok = await ShowDialogAsync(Loc.Get("Dlg_RestoreTitle"), Loc.Format("Dlg_RestoreMsg", latest), Loc.Get("Dlg_Restore"), Loc.Get("T_Cancel"));
            if (ok != 0) return;
            try
            {
                await Task.Run(() => BackupService.Restore(_game.Folder, latest));
                await ShowMessageAsync(Loc.Get("Dlg_RestoredTitle"), Loc.Get("Dlg_Restored"));
                await RefreshAsync();
            }
            catch (UnauthorizedAccessException) { await ShowMessageAsync(Loc.Get("Dlg_ErrorTitle"), Loc.Get("Err_AccessDenied")); }
            catch (LauncherException ex) { await ShowMessageAsync(Loc.Get("Dlg_ErrorTitle"), Loc.Format(ex.Key, ex.Args)); }
        }

        async Task MarkPatchedAsync()
        {
            int ok = await ShowDialogAsync(Loc.Get("Dlg_MarkTitle"), Loc.Format("Dlg_MarkMsg", _config.Patch.PatchLevel), Loc.Get("Dlg_Confirm"), Loc.Get("T_Cancel"));
            if (ok != 0) return;
            string exe = _game.ExePath;
            _settings.UserTrustedPatchedExeSha256 = await Task.Run(() => Sha256Util.HashFile(exe));
            SettingsStore.Save(_settings);
            await RefreshAsync();
        }

        async Task OpenHostsAsync()
        {
            int ok = await ShowDialogAsync(Loc.Get("Dlg_HostsTitle"), Loc.Get("Dlg_HostsMsg"), Loc.Get("Dlg_Continue"), Loc.Get("T_Cancel"));
            if (ok != 0) return;
            try
            {
                string bak = await Task.Run(() => HostsService.BackupHosts());
                Logger.Info("hosts backup created");
                HostsNotice = Loc.Format("Hosts_Backup", bak);
                HostsService.OpenInElevatedNotepad();
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { }
            catch (Exception ex) { Logger.Error("open hosts", ex); await ShowMessageAsync(Loc.Get("Dlg_ErrorTitle"), Loc.Get("Err_Unknown")); }
        }

        void CopyHosts()
        {
            try { Clipboard.SetText(HostsService.BuildLines(_config.HostsEntries)); HostsNotice = Loc.Get("Hosts_Copied"); }
            catch (Exception ex) { Logger.Warn("clipboard: " + ex.Message); }
        }

        async Task TroubleshootAsync()
        {
            TroubleBusy = true;
            try { _trouble = await NetworkProbe.TroubleshootAsync(_config, _game, CancellationToken.None); RebuildTrouble(); }
            finally { TroubleBusy = false; }
        }

        async Task CheckLauncherUpdateAsync()
        {
            UpdateText = Loc.Get("Upd_Checking");
            _update = await LauncherUpdateChecker.CheckAsync(_config, CancellationToken.None);
            RefreshUpdateText();
            CommandManager_Invalidate();
        }
        static void CommandManager_Invalidate() { System.Windows.Input.CommandManager.InvalidateRequerySuggested(); }

        static void OpenUrl(string url)
        {
            if (!UrlRules.IsHttps(url)) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { Logger.Warn("open url: " + ex.Message); }
        }

        static void OpenFolder(string path)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", Elevation.Quote(path)) { UseShellExecute = true }); }
            catch (Exception ex) { Logger.Warn("open folder: " + ex.Message); }
        }

        // ---------- patch UI bridge ----------
        public void SetStep(PatchStage stage, StageState state)
        {
            Steps[(int)stage].State = state.ToString().ToLowerInvariant();
        }

        public void AddLog(string line)
        {
            PatchLog.Add(DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + line);
            while (PatchLog.Count > 60) PatchLog.RemoveAt(0);
        }

        public async Task<bool> ConfirmInstallAsync(string patchName, string backupDir, bool needsAdmin)
        {
            string msg = Loc.Format("Dlg_ConfirmMsg", patchName, backupDir) + (needsAdmin ? "\n\n" + Loc.Get("Dlg_NeedsAdmin") : "");
            int r = await ShowDialogAsync(Loc.Get("Dlg_ConfirmTitle"), msg, Loc.Get("Dlg_Install"), Loc.Get("T_Cancel"));
            return r == 0;
        }

        sealed class PatchUiBridge : IPatchUi
        {
            readonly MainViewModel _vm;
            public PatchUiBridge(MainViewModel vm) { _vm = vm; }
            System.Windows.Threading.Dispatcher D { get { return Application.Current.Dispatcher; } }
            public void StageChanged(PatchStage stage, StageState state) { D.BeginInvoke(new Action(() => _vm.SetStep(stage, state))); }
            public void Progress(double percent) { D.BeginInvoke(new Action(() => _vm.PatchProgress = percent)); }
            public void Log(string key, params object[] args) { D.BeginInvoke(new Action(() => _vm.AddLog(Loc.Format(key, args)))); }
            public Task<bool> ConfirmInstallAsync(string patchName, string backupFolder, bool needsAdmin)
            {
                return D.InvokeAsync(() => _vm.ConfirmInstallAsync(patchName, backupFolder, needsAdmin)).Task.Unwrap();
            }
        }
    }
}
