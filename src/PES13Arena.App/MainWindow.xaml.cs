using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace PES13Arena.UI
{
    public partial class MainWindow : Window
    {
        readonly MainViewModel _vm;

        public MainWindow(MainViewModel vm)
        {
            InitializeComponent();
            _vm = vm;
            DataContext = vm;
            vm.PickExe = PickExe;
            vm.PropertyChanged += OnVmChanged;

            // Small laptop screens (1366x768): never let the window be taller than the work area.
            var wa = SystemParameters.WorkArea;
            if (Height > wa.Height) Height = wa.Height;
            if (Width > wa.Width) Width = wa.Width;
            MinHeight = Math.Min(MinHeight, wa.Height);
            MinWidth = Math.Min(MinWidth, wa.Width);

            // Maximize is disabled on purpose: a launcher has a fixed useful size and the custom frame misbehaves when maximized.
            StateChanged += (s, e) => { if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal; };
        }

        string PickExe()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "pes2013.exe|pes2013.exe|*.exe|*.exe",
                CheckFileExists = true,
                Title = "pes2013.exe"
            };
            return dlg.ShowDialog(this) == true ? dlg.FileName : null;
        }

        void OnVmChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "CurrentPage" && !ThemeManager.ReduceEffects)
            {
                FrameworkElement page = null;
                switch (_vm.CurrentPage)
                {
                    case "home": page = HomePage; break;
                    case "patch": page = PatchPage; break;
                    case "online": page = OnlinePage; break;
                    case "settings": page = SettingsPage; break;
                }
                if (page != null) page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
            }
            else if (e.PropertyName == "IsDialogVisible" && _vm.IsDialogVisible)
            {
                Dispatcher.BeginInvoke(new Action(() => DialogPanel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First))), DispatcherPriority.Input);
            }
        }

        void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && _vm.IsDialogVisible) { _vm.CancelDialog(); e.Handled = true; }
        }

        void Min_Click(object sender, RoutedEventArgs e) { WindowState = WindowState.Minimized; }
        void Close_Click(object sender, RoutedEventArgs e) { Close(); }
    }
}
