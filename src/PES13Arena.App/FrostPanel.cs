using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PES13Arena.UI
{
    /// <summary>
    /// The one "liquid glass" surface type. WPF has no backdrop blur, so the panel paints the matching
    /// part of a pre-blurred copy of the window background. That costs one image brush, not a live effect.
    /// </summary>
    public class FrostPanel : ContentControl
    {
        Border _frost;
        Border _sheen;
        readonly ImageBrush _brush = new ImageBrush { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
        Rect _last;

        static FrostPanel()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(FrostPanel), new FrameworkPropertyMetadata(typeof(FrostPanel)));
        }

        public FrostPanel()
        {
            Loaded += (s, e) =>
            {
                ThemeManager.ThemeChanged += Refresh; ThemeManager.EffectsChanged += Refresh;
                LayoutUpdated += OnLayoutUpdated;
                Refresh();
            };
            Unloaded += (s, e) =>
            {
                ThemeManager.ThemeChanged -= Refresh; ThemeManager.EffectsChanged -= Refresh;
                LayoutUpdated -= OnLayoutUpdated;
            };
        }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            _frost = GetTemplateChild("PART_Frost") as Border;
            _sheen = GetTemplateChild("PART_Sheen") as Border;
            if (_frost != null) _frost.Background = _brush;
            Refresh();
        }

        void Refresh()
        {
            if (_frost == null) return;
            bool on = !ThemeManager.ReduceEffects;
            _frost.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (_sheen != null) _sheen.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            _brush.ImageSource = Application.Current.TryFindResource("ImgBgBlur") as ImageSource;
            _last = Rect.Empty;
            UpdateViewbox();
        }

        void OnLayoutUpdated(object sender, System.EventArgs e) { UpdateViewbox(); }

        void UpdateViewbox()
        {
            if (_frost == null || !_frost.IsVisible || ActualWidth < 1) return;
            var win = Window.GetWindow(this);
            var bg = win == null ? null : win.FindName("BgLayer") as FrameworkElement;
            if (bg == null || bg.ActualWidth < 1 || bg.ActualHeight < 1) return;
            try
            {
                Point tl = bg.PointFromScreen(_frost.PointToScreen(new Point(0, 0)));
                Point br = bg.PointFromScreen(_frost.PointToScreen(new Point(_frost.ActualWidth, _frost.ActualHeight)));
                var r = new Rect(tl.X / bg.ActualWidth, tl.Y / bg.ActualHeight, (br.X - tl.X) / bg.ActualWidth, (br.Y - tl.Y) / bg.ActualHeight);
                if (r == _last || r.Width <= 0 || r.Height <= 0) return;
                _last = r;
                _brush.Viewbox = r;
            }
            catch { /* not yet attached to a presentation source */ }
        }
    }
}
