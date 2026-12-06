using System;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PES13Arena.Core;

namespace PES13Arena.UI
{
    public partial class App : Application
    {
        Mutex _single;

        protected override void OnStartup(StartupEventArgs e)
        {
            // Elevated helper mode: apply a verified patch zip, then exit. No window is shown.
            if (e.Args.Length == 5 && e.Args[0] == "--apply-zip")
            {
                int written;
                int code = PatchInstaller.ApplyZip(e.Args[1], e.Args[2], e.Args[3], e.Args[4], out written);
                Logger.Info("elevated apply-zip exit " + code + ", files " + written);
                Environment.Exit(code);
                return;
            }

            bool created;
            _single = new Mutex(true, "PES13Arena.Launcher.SingleInstance", out created);
            if (!created) { Environment.Exit(0); return; }

            base.OnStartup(e);
            Logger.PruneOld(14);
            DispatcherUnhandledException += (s, a) =>
            {
                Logger.Error("unhandled UI exception", a.Exception);
                a.Handled = true;
            };

            var settings = SettingsStore.Load();
            if (!settings.FirstRunDone)
            {
                // Weak graphics (WPF render tier below 2) start with reduced effects.
                settings.ReduceEffects = (RenderCapability.Tier >> 16) < 2;
                settings.FirstRunDone = true;
                SettingsStore.Save(settings);
            }
            if (settings.ReduceEffects)
                Timeline.DesiredFrameRateProperty.OverrideMetadata(typeof(Timeline), new FrameworkPropertyMetadata(30));

            ThemeManager.ReduceEffects = settings.ReduceEffects;
            ThemeManager.ApplyTheme(settings.Theme);
            ThemeManager.ApplyLanguage(settings.Language);

            var vm = new MainViewModel(settings);
            var win = new MainWindow(vm);
            MainWindow = win;
            win.Show();
            vm.StartAsync();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { if (_single != null) _single.ReleaseMutex(); } catch { }
            base.OnExit(e);
        }
    }
}
