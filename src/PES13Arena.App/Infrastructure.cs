using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using PES13Arena.Core;

namespace PES13Arena.UI
{
    public abstract class ObservableObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value; Raise(name); return true;
        }
        protected void Raise([CallerMemberName] string name = null)
        {
            var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs(name));
        }
    }

    public class StatusItem : ObservableObject
    {
        string _text = "", _state = "unknown", _detail = "";
        public string Text { get { return _text; } set { Set(ref _text, value); } }
        public string State { get { return _state; } set { Set(ref _state, value); } }     // ok | warn | bad | unknown | active | pending | done | failed
        public string Detail { get { return _detail; } set { Set(ref _detail, value); Raise("HasDetail"); } }
        public bool HasDetail { get { return !string.IsNullOrEmpty(_detail); } }
    }

    public class DialogButton
    {
        public string Text { get; set; }
        public int Index { get; set; }
        public bool IsPrimary { get; set; }
    }

    public class RelayCommand : ICommand
    {
        readonly Action<object> _run; readonly Func<object, bool> _can;
        public RelayCommand(Action<object> run, Func<object, bool> can = null) { _run = run; _can = can; }
        public bool CanExecute(object p) { return _can == null || _can(p); }
        public void Execute(object p) { _run(p); }
        public event EventHandler CanExecuteChanged { add { CommandManager.RequerySuggested += value; } remove { CommandManager.RequerySuggested -= value; } }
    }

    public class AsyncCommand : ICommand
    {
        readonly Func<object, Task> _run; readonly Func<object, bool> _can; bool _running;
        public static Action<Exception> OnError;
        public AsyncCommand(Func<object, Task> run, Func<object, bool> can = null) { _run = run; _can = can; }
        public bool CanExecute(object p) { return !_running && (_can == null || _can(p)); }
        public async void Execute(object p)
        {
            if (_running) return;
            _running = true; CommandManager.InvalidateRequerySuggested();
            try { await _run(p); }
            catch (Exception ex) { Logger.Error("command failed", ex); if (OnError != null) OnError(ex); }
            finally { _running = false; CommandManager.InvalidateRequerySuggested(); }
        }
        public event EventHandler CanExecuteChanged { add { CommandManager.RequerySuggested += value; } remove { CommandManager.RequerySuggested -= value; } }
    }

    /// <summary>Compares CurrentPage with the converter parameter. Returns bool or Visibility depending on the target.</summary>
    public class PageConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool match = string.Equals(value as string, parameter as string, StringComparison.Ordinal);
            if (targetType == typeof(Visibility)) return match ? Visibility.Visible : Visibility.Collapsed;
            return match;
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { throw new NotSupportedException(); }
    }

    public class InverseBoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return (value is bool && (bool)value) ? Visibility.Collapsed : Visibility.Visible;
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { throw new NotSupportedException(); }
    }

    public class InverseBoolConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) { return !(value is bool && (bool)value); }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return !(value is bool && (bool)value); }
    }

    /// <summary>Localised text lookup. Strings live in Strings/fa.xaml and Strings/en.xaml.</summary>
    public static class Loc
    {
        public static string Get(string key)
        {
            var s = Application.Current.TryFindResource(key) as string;
            return s ?? ("[" + key + "]");
        }
        public static string Format(string key, params object[] args)
        {
            try { return string.Format(CultureInfo.InvariantCulture, Get(key), args); }
            catch (FormatException) { return Get(key); }
        }
    }

    public static class ThemeManager
    {
        public static bool ReduceEffects;
        public static string CurrentTheme = "dark";
        public static string CurrentLanguage = "fa";
        public static event Action ThemeChanged;     // frosted panels re-read their images
        public static event Action EffectsChanged;

        static void Swap(int index, string uri)
        {
            var dicts = Application.Current.Resources.MergedDictionaries;
            var next = new ResourceDictionary { Source = new Uri(uri, UriKind.Absolute) };
            dicts[index] = next;
        }

        public static void ApplyTheme(string theme)
        {
            CurrentTheme = theme == "light" ? "light" : "dark";
            Swap(0, "pack://application:,,,/Themes/" + (CurrentTheme == "light" ? "Light" : "Dark") + ".xaml");
            // Only the images of the active theme are decoded, to keep RAM low.
            Application.Current.Resources["ImgBg"] = LoadImage("bg-" + CurrentTheme + ".jpg", 1440);
            Application.Current.Resources["ImgBgBlur"] = LoadImage("bg-" + CurrentTheme + "-blur.jpg", 800);
            var h = ThemeChanged; if (h != null) h();
        }

        public static void ApplyLanguage(string lang)
        {
            CurrentLanguage = lang == "en" ? "en" : "fa";
            Swap(1, "pack://application:,,,/Strings/" + CurrentLanguage + ".xaml");
        }

        public static void ApplyEffects(bool reduce)
        {
            ReduceEffects = reduce;
            var h = EffectsChanged; if (h != null) h();
        }

        static BitmapImage LoadImage(string name, int decodeWidth)
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.UriSource = new Uri("pack://application:,,,/Assets/Images/" + name, UriKind.Absolute);
            b.DecodePixelWidth = decodeWidth;
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.EndInit();
            b.Freeze();
            return b;
        }
    }
}
