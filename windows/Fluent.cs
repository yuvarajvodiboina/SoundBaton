using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Microsoft.Win32;
using WinColor = System.Windows.Media.Color;
using Path = System.Windows.Shapes.Path;

namespace SoundBaton;

/// <summary>
/// Windows 11 (Fluent) look for the WPF windows: Mica backdrop, system light/dark theme and accent
/// colour, Segoe UI Variable + Segoe Fluent Icons, cards, toggle switches and buttons. All in code
/// (no XAML), so the app builds anywhere.
/// </summary>
internal static class Fluent
{
    public static bool Dark { get; private set; } = true;
    public static Brush Text = Brushes.White, TextSecondary = Brushes.Gray, TextTertiary = Brushes.Gray;
    public static Brush Card = Brushes.Transparent, CardHover = Brushes.Transparent, CardStroke = Brushes.Transparent;
    public static Brush Subtle = Brushes.Transparent, SubtleHover = Brushes.Transparent, Divider = Brushes.Transparent;
    public static Brush Accent = Brushes.DodgerBlue, OnAccent = Brushes.Black, SolidBackground = Brushes.Black;
    public static WinColor AccentColor = Colors.DodgerBlue;
    public static Brush Green = Brushes.LimeGreen, Orange = Brushes.Orange, Red = Brushes.Red;

    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily DisplayFont = new("Segoe UI Variable Display, Segoe UI");
    public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private static SolidColorBrush B(byte a, byte r, byte g, byte b) { var x = new SolidColorBrush(WinColor.FromArgb(a, r, g, b)); x.Freeze(); return x; }

    public static void Load()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            Dark = k?.GetValue("AppsUseLightTheme") is int v ? v == 0 : true;
        }
        catch { Dark = true; }

        try
        {
            var ui = new Windows.UI.ViewManagement.UISettings();
            var c = ui.GetColorValue(Dark ? Windows.UI.ViewManagement.UIColorType.AccentLight2 : Windows.UI.ViewManagement.UIColorType.AccentDark1);
            AccentColor = WinColor.FromArgb(255, c.R, c.G, c.B);
        }
        catch { AccentColor = Dark ? WinColor.FromRgb(0x99, 0xEB, 0xFF) : WinColor.FromRgb(0x00, 0x5F, 0xB8); }
        Accent = new SolidColorBrush(AccentColor); Accent.Freeze();

        if (Dark)
        {
            Text = B(255, 255, 255, 255); TextSecondary = B(200, 255, 255, 255); TextTertiary = B(139, 255, 255, 255);
            Card = B(13, 255, 255, 255); CardHover = B(21, 255, 255, 255); CardStroke = B(25, 0, 0, 0);
            Subtle = B(15, 255, 255, 255); SubtleHover = B(24, 255, 255, 255); Divider = B(21, 255, 255, 255);
            OnAccent = B(255, 0, 0, 0); SolidBackground = B(255, 32, 32, 32);
            Green = B(255, 108, 203, 95); Orange = B(255, 252, 225, 0); Red = B(255, 255, 153, 164);
        }
        else
        {
            Text = B(228, 0, 0, 0); TextSecondary = B(158, 0, 0, 0); TextTertiary = B(114, 0, 0, 0);
            Card = B(179, 255, 255, 255); CardHover = B(128, 249, 249, 249); CardStroke = B(15, 0, 0, 0);
            Subtle = B(9, 0, 0, 0); SubtleHover = B(15, 0, 0, 0); Divider = B(15, 0, 0, 0);
            OnAccent = B(255, 255, 255, 255); SolidBackground = B(255, 243, 243, 243);
            Green = B(255, 15, 123, 15); Orange = B(255, 157, 93, 0); Red = B(255, 196, 43, 28);
        }
    }

    // ---- Mica ----

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins m);
    [StructLayout(LayoutKind.Sequential)] private struct Margins { public int L, R, T, B; }

    /// <summary>Gives a window the Windows 11 Mica backdrop (solid colour on older Windows).</summary>
    public static void ApplyBackdrop(Window w)
    {
        w.Background = SolidBackground;
        w.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            int dark = Dark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));            // dark title bar
            if (Environment.OSVersion.Version.Build < 22000) return;
            int round = 2;
            DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));           // rounded corners
            if (Environment.OSVersion.Version.Build < 22621) return;
            var m = new Margins { L = -1, R = -1, T = -1, B = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref m);
            int mica = 2;                                                        // DWMSBT_MAINWINDOW
            if (DwmSetWindowAttribute(hwnd, 38, ref mica, sizeof(int)) == 0)
            {
                w.Background = Brushes.Transparent;
                HwndSource.FromHwnd(hwnd)!.CompositionTarget.BackgroundColor = Colors.Transparent;
            }
        };
    }

    // ---- text ----

    public static TextBlock T(string text, double size = 14, FontWeight? weight = null, Brush? color = null, bool wrap = false) => new()
    {
        Text = text,
        FontSize = size,
        FontFamily = size >= 20 ? DisplayFont : Font,
        FontWeight = weight ?? FontWeights.Normal,
        Foreground = color ?? Text,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
    };

    public static TextBlock Title(string text) => T(text, 28, FontWeights.SemiBold);
    public static TextBlock Subtitle(string text) => T(text, 20, FontWeights.SemiBold);
    public static TextBlock Caption(string text, bool wrap = true) => T(text, 12, color: TextSecondary, wrap: wrap);
    public static TextBlock BodyStrong(string text) => T(text, 14, FontWeights.SemiBold);

    public static TextBlock Icon(string glyph, double size = 16, Brush? color = null) => new()
    {
        Text = glyph, FontFamily = Icons, FontSize = size, Foreground = color ?? Text,
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
    };

    // Segoe Fluent Icons code points
    public const string IcHome = "", IcSettings = "", IcLink = "", IcHelp = "",
        IcHeadphones = "", IcPhone = "", IcLock = "", IcPause = "", IcPower = "",
        IcBattery = "", IcBluetooth = "", IcKeyboard = "", IcSwitch = "", IcLaptop = "",
        IcCheck = "", IcPlay = "", IcRefresh = "", IcInfo = "", IcCharge = "",
        IcShield = "", IcClock = "", IcChevron = "", IcDelete = "", IcDoc = "", IcApp = "",
        IcWarning = "\uE7BA", IcBell = "\uEA8F";

    // ---- cards ----

    public static Border CardBox(UIElement child, Thickness? padding = null, double radius = 8) => new()
    {
        Background = Card,
        BorderBrush = CardStroke,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(radius),
        Padding = padding ?? new Thickness(16),
        Child = child,
    };

    /// <summary>A Settings-app style row: icon, title, description, and a control on the right.</summary>
    public static Border SettingCard(string glyph, string title, string description, FrameworkElement control)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Icon(glyph, glyph == IcBattery || glyph == IcCharge ? 24 : glyph == IcPause ? 16 : 18);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.Width = 24; icon.TextAlignment = TextAlignment.Center;
        g.Children.Add(icon);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        texts.Children.Add(T(title, 14));
        if (!string.IsNullOrEmpty(description)) texts.Children.Add(Caption(description));
        Grid.SetColumn(texts, 1);
        g.Children.Add(texts);
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 2);
        g.Children.Add(control);
        var card = CardBox(g, new Thickness(16, 14, 16, 14));
        card.MinHeight = 68;
        card.Margin = new Thickness(0, 0, 0, 4);
        return card;
    }

    // ---- buttons ----

    private static ControlTemplate ButtonTemplate()
    {
        var t = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border)) { Name = "bd" };
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        bd.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
        bd.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = RelativeSource.TemplatedParent });
        bd.SetBinding(Border.BorderThicknessProperty, new Binding("BorderThickness") { RelativeSource = RelativeSource.TemplatedParent });
        bd.SetBinding(Border.PaddingProperty, new Binding("Padding") { RelativeSource = RelativeSource.TemplatedParent });
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetBinding(ContentPresenter.HorizontalAlignmentProperty, new Binding("HorizontalContentAlignment") { RelativeSource = RelativeSource.TemplatedParent });
        cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        bd.AppendChild(cp);
        t.VisualTree = bd;
        var off = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        off.Setters.Add(new Setter(UIElement.OpacityProperty, 0.42, "bd"));
        t.Triggers.Add(off);
        return t;
    }

    private static ControlTemplate? _btn;

    public static Button Button(string text, Action onClick, bool accent = false, string? glyph = null)
    {
        _btn ??= ButtonTemplate();
        object content = text;
        if (glyph != null)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(Icon(glyph, 14, accent ? OnAccent : Text));
            var tb = T(text, 14, color: accent ? OnAccent : Text);
            tb.Margin = new Thickness(8, 0, 0, 0);
            sp.Children.Add(tb);
            content = sp;
        }
        var b = new Button
        {
            Template = _btn,
            Content = content,
            FontFamily = Font,
            FontSize = 14,
            Padding = new Thickness(14, 6, 14, 7),
            MinHeight = 32,
            Background = accent ? Accent : Subtle,
            Foreground = accent ? OnAccent : Text,
            BorderBrush = accent ? Brushes.Transparent : CardStroke,
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        AutomationProperties.SetName(b, text);   // screen readers read the label, not just "button"
        b.Click += (_, _) => onClick();
        Motion.Pressable(b);
        return b;
    }

    /// <summary>Changes a button's label (and what screen readers say for it).</summary>
    public static void SetLabel(Button b, string text, string? spoken = null)
    {
        if (b.Content is StackPanel sp && sp.Children.Count > 1 && sp.Children[1] is TextBlock tb) tb.Text = text;
        else b.Content = text;
        AutomationProperties.SetName(b, spoken ?? text);
    }

    public static TextBlock Link(string text, Action onClick)
    {
        var t = T(text, 14, color: Accent);
        t.Cursor = Cursors.Hand;
        t.MouseLeftButtonUp += (_, _) => onClick();
        t.MouseEnter += (_, _) => t.TextDecorations = TextDecorations.Underline;
        t.MouseLeave += (_, _) => t.TextDecorations = null;
        return t;
    }
}

/// <summary>Windows 11 toggle switch with an "On/Off" label, like the Settings app.</summary>
internal sealed class FluentToggle : StackPanel
{
    private readonly Border _track = new() { Width = 40, Height = 20, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1) };
    private readonly Ellipse _thumb = new() { Width = 12, Height = 12, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
    private readonly TranslateTransform _move = new();
    private readonly TextBlock _label = Fluent.T("Off", 14);
    private bool _on;
    public event Action<bool>? Toggled;

    public FluentToggle(bool on)
    {
        Orientation = Orientation.Horizontal;
        Cursor = Cursors.Hand;
        Background = Brushes.Transparent;
        _thumb.RenderTransform = _move;
        _track.Child = new Grid { Children = { _thumb } };
        _label.Margin = new Thickness(0, 0, 12, 0);
        _label.VerticalAlignment = VerticalAlignment.Center;
        _label.MinWidth = 24;
        Children.Add(_label);
        Children.Add(_track);
        MouseLeftButtonUp += (_, _) => { IsOn = !IsOn; Toggled?.Invoke(IsOn); };
        MouseEnter += (_, _) => { _thumb.Width = _thumb.Height = 14; Place(false); };
        MouseLeave += (_, _) => { _thumb.Width = _thumb.Height = 12; Place(false); };
        _on = on;
        Paint(false);
    }

    public bool IsOn
    {
        get => _on;
        set { if (_on == value) return; _on = value; Paint(true); }
    }

    private void Paint(bool animate)
    {
        _track.Background = _on ? Fluent.Accent : Brushes.Transparent;
        _track.BorderBrush = _on ? Fluent.Accent : Fluent.TextSecondary;
        _thumb.Fill = _on ? Fluent.OnAccent : Fluent.TextSecondary;
        _label.Text = _on ? "On" : "Off";
        Place(animate);
    }

    private void Place(bool animate)
    {
        double x = _on ? 38 - 4 - _thumb.Width : 4;
        if (animate) _move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase() });
        else { _move.BeginAnimation(TranslateTransform.XProperty, null); _move.X = x; }
    }
}

/// <summary>A row of mutually exclusive choices (like a segmented control) with a sliding highlight.</summary>
/// <summary>
/// A clickable area that is also a real button for the keyboard (Tab, Enter, Space) and for
/// screen readers and UI Automation (name + Invoke), which a plain Border isn't.
/// A click is a press AND a release on it.
/// </summary>
internal sealed class Pressable : Border
{
    public event Action? Invoked;
    private bool _pressed;

    public Pressable(string name)
    {
        Focusable = true;
        Cursor = Cursors.Hand;
        AutomationProperties.SetName(this, name);
    }

    public void Invoke() => Invoked?.Invoke();

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _pressed = true; CaptureMouse(); e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var at = e.GetPosition(this);
        bool inside = at.X >= 0 && at.Y >= 0 && at.X <= ActualWidth && at.Y <= ActualHeight;
        bool mine = _pressed && inside;
        _pressed = false; ReleaseMouseCapture();
        if (mine) { e.Handled = true; Invoke(); }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) { _pressed = false; base.OnLostMouseCapture(e); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space) { e.Handled = true; Invoke(); }
        else base.OnKeyDown(e);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer : FrameworkElementAutomationPeer, IInvokeProvider
    {
        public Peer(Pressable owner) : base(owner) { }
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        protected override string GetClassNameCore() => "Button";
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
        public override object GetPattern(PatternInterface p) => p == PatternInterface.Invoke ? this : base.GetPattern(p);
        void IInvokeProvider.Invoke() => ((Pressable)Owner).Invoke();
    }
}

internal sealed class Segmented : Border
{
    private readonly List<(string value, Pressable box, TextBlock text)> _items = new();
    private readonly Border _thumb = new() { CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Hidden };
    private readonly TranslateTransform _slide = new();
    private readonly UniformGrid _grid = new() { Rows = 1 };
    private string? _selected;
    public event Action<string>? Picked;

    public Segmented(params (string value, string label)[] items)
    {
        Background = Fluent.Subtle;
        BorderBrush = Fluent.CardStroke;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(6);
        Padding = new Thickness(3);
        _thumb.Background = Fluent.Accent;
        _thumb.RenderTransform = _slide;
        foreach (var (value, label) in items)
        {
            var text = Fluent.T(label, 14);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            var box = new Pressable(label) { CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 6, 12, 7), Child = text, Background = Brushes.Transparent };
            // (Pressable: a pick is a press AND a release on the same choice. Release alone isn't
            // enough: when the page above changes height as the AirPods leave, the row moves under
            // a click that began elsewhere.)
            box.Invoked += () => Picked?.Invoke(value);
            _items.Add((value, box, text));
            _grid.Children.Add(box);
        }
        var layers = new Grid();
        layers.Children.Add(_thumb);
        layers.Children.Add(_grid);
        Child = layers;
        _grid.SizeChanged += (_, _) => Place(false);
    }

    public void Select(string value)
    {
        if (_selected == value) return;
        bool first = _selected == null;
        _selected = value;
        foreach (var (v, box, text) in _items)
        {
            bool on = v == value;
            AutomationProperties.SetItemStatus(box, on ? "Selected" : "");
            text.Foreground = on ? Fluent.OnAccent : Fluent.Text;
            text.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        }
        Place(!first);
    }

    private void Place(bool animate)
    {
        int i = _items.FindIndex(x => x.value == _selected);
        if (i < 0 || _grid.ActualWidth <= 0) { _thumb.Visibility = Visibility.Hidden; return; }
        double w = _grid.ActualWidth / _items.Count;
        _thumb.Width = w;
        _thumb.Visibility = Visibility.Visible;
        Motion.To(_slide, TranslateTransform.XProperty, i * w, animate ? 260 : 0);
    }
}

/// <summary>Circular battery gauge; the ring animates to new values.</summary>
internal sealed class BatteryGauge : Grid
{
    private readonly Path _arc = new() { StrokeThickness = 5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly TextBlock _pct = Fluent.T("—", 15, FontWeights.SemiBold);
    private readonly TextBlock _label;
    private readonly string _labelText;
    private const double Size = 60;

    public static readonly DependencyProperty ShownProperty = DependencyProperty.Register(
        nameof(Shown), typeof(double), typeof(BatteryGauge), new PropertyMetadata(0.0, (d, _) => ((BatteryGauge)d).Draw()));
    public double Shown { get => (double)GetValue(ShownProperty); set => SetValue(ShownProperty, value); }

    public BatteryGauge(string label)
    {
        Width = Size;
        Margin = new Thickness(0, 0, 28, 0);
        var ring = new Grid { Width = Size, Height = Size };
        ring.Children.Add(new Ellipse { Stroke = Fluent.Subtle, StrokeThickness = 5 });
        ring.Children.Add(_arc);
        _pct.HorizontalAlignment = HorizontalAlignment.Center;
        _pct.VerticalAlignment = VerticalAlignment.Center;
        ring.Children.Add(_pct);
        _labelText = label;
        _label = Fluent.Caption(label, false);
        _label.HorizontalAlignment = HorizontalAlignment.Center;
        _label.Margin = new Thickness(0, 8, 0, 0);
        var sp = new StackPanel();
        sp.Children.Add(ring);
        sp.Children.Add(_label);
        Children.Add(sp);
    }

    private int? _value;

    public void Set(int? pct, bool charging = false, bool inEar = false)
    {
        _pct.Text = pct is int v ? $"{v}%" : "—";
        _label.Text = _labelText + (charging ? " ⚡" : "");
        _label.Foreground = inEar ? Fluent.Text : Fluent.TextSecondary;   // brighter label = in your ear
        int p = pct is int x && x > 0 ? x : 0;
        _arc.Stroke = charging || p > 20 ? Fluent.Green : p > 10 ? Fluent.Orange : Fluent.Red;
        if (_value == pct) return;
        _value = pct;
        Motion.To(this, ShownProperty, p, 700);
    }

    private void Draw()
    {
        double p = Shown;
        if (p <= 0.5) { _arc.Data = null; return; }
        double r = (Size - 5) / 2, c = Size / 2;
        double angle = Math.Min(359.9, 360.0 * p / 100);
        double rad = (angle - 90) * Math.PI / 180;
        var fig = new PathFigure { StartPoint = new Point(c, c - r), IsClosed = false };
        fig.Segments.Add(new ArcSegment(new Point(c + r * Math.Cos(rad), c + r * Math.Sin(rad)), new Size(r, r), 0, angle > 180, SweepDirection.Clockwise, true));
        _arc.Data = new PathGeometry(new[] { fig });
    }
}

/// <summary>A simple drawing of a pair of AirPods Pro.</summary>
internal sealed class AirPodsArt : Canvas
{
    public AirPodsArt(double scale = 1)
    {
        Width = 150 * scale; Height = 120 * scale;
        var body = new LinearGradientBrush(WinColor.FromRgb(0xFF, 0xFF, 0xFF), WinColor.FromRgb(0xD8, 0xDB, 0xE2), 90);
        var edge = new SolidColorBrush(WinColor.FromArgb(40, 0, 0, 0));
        void Bud(double x, bool mirror)
        {
            var g = new Canvas { RenderTransform = new TransformGroup { Children = { new ScaleTransform(mirror ? -scale : scale, scale), new TranslateTransform(x * scale + (mirror ? 60 * scale : 0), 6 * scale) } } };
            g.Children.Add(new Ellipse { Width = 50, Height = 46, Fill = body, Stroke = edge, StrokeThickness = 1 });
            var tip = new Ellipse { Width = 24, Height = 22, Fill = new SolidColorBrush(WinColor.FromRgb(0xE9, 0xEB, 0xEF)), Stroke = edge, StrokeThickness = 1 };
            SetLeft(tip, 30); SetTop(tip, 10); g.Children.Add(tip);
            var stem = new Rectangle { Width = 16, Height = 58, RadiusX = 8, RadiusY = 8, Fill = body, Stroke = edge, StrokeThickness = 1 };
            SetLeft(stem, 10); SetTop(stem, 34); g.Children.Add(stem);
            var mic = new Rectangle { Width = 8, Height = 4, RadiusX = 2, RadiusY = 2, Fill = new SolidColorBrush(WinColor.FromRgb(0x3A, 0x3A, 0x3C)) };
            SetLeft(mic, 14); SetTop(mic, 84); g.Children.Add(mic);
            Children.Add(g);
        }
        Bud(10, false);
        Bud(80, true);
        Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Opacity = 0.35, Direction = 270 };
    }
}

/// <summary>Pictures shipped inside the exe (earbuds art, app icon).</summary>
internal static class Art
{
    private static System.Windows.Media.Imaging.BitmapImage? Load(string name)
    {
        try
        {
            using var s = typeof(Art).Assembly.GetManifestResourceStream("SoundBaton." + name);
            if (s == null) return null;
            var b = new System.Windows.Media.Imaging.BitmapImage();
            b.BeginInit();
            b.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            b.StreamSource = s;
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch { return null; }
    }

    public static readonly ImageSource? Earbuds = Load("earbuds.png");
    public static readonly ImageSource? AppIcon = Load("icon.png");

    public static byte[]? IcoBytes { get; } = Bytes("app.ico");

    private static byte[]? Bytes(string name)
    {
        try
        {
            using var s = typeof(Art).Assembly.GetManifestResourceStream("SoundBaton." + name);
            if (s == null) return null;
            using var m = new MemoryStream(); s.CopyTo(m); return m.ToArray();
        }
        catch { return null; }
    }

    private static System.Windows.Media.Imaging.BitmapDecoder? IcoDecoder() =>
        IcoBytes == null ? null : System.Windows.Media.Imaging.BitmapDecoder.Create(new MemoryStream(IcoBytes),
            System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);

    /// <summary>For Window.Icon: the multi-size .ico, so Windows uses the 16/24/32 px images drawn for those
    /// sizes in the title bar and taskbar instead of shrinking one big picture (which looks pixelated).</summary>
    public static ImageSource? WindowIcon
    {
        get { try { return IcoDecoder()?.Frames[0]; } catch { return AppIcon; } }
    }

    /// <summary>The icon frame closest to (and not smaller than) the given pixel size.</summary>
    public static ImageSource? IconFrame(int px)
    {
        try
        {
            var frames = IcoDecoder()?.Frames;
            if (frames == null || frames.Count == 0) return AppIcon;
            return frames.Where(f => f.PixelWidth >= px).OrderBy(f => f.PixelWidth).FirstOrDefault()
                ?? frames.OrderByDescending(f => f.PixelWidth).First();
        }
        catch { return AppIcon; }
    }

    /// <summary>Sharp app icon for the UI at the given size in DIPs.</summary>
    public static FrameworkElement Logo(double size)
    {
        // Use the .ico frame drawn for exactly this many screen pixels (24 px at 100%, 48 px at 200%…).
        var img = new Image { Source = IconFrame((int)size), Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        img.Loaded += (_, _) => img.Source = IconFrame((int)Math.Round(size * VisualTreeHelper.GetDpi(img).DpiScaleX));
        return img;
    }

    /// <summary>The earbuds picture at the given size (drawn fallback if missing).</summary>
    public static FrameworkElement EarbudsImage(double size)
    {
        if (Earbuds == null) return new AirPodsArt(size / 150);
        // the picture is wider than tall: don't reserve a square (it leaves a gap below)
        var img = new Image { Source = Earbuds, Width = size, Height = size * 0.74, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        return img;
    }
}

/// <summary>"This PC ——(earbuds)—— Mac": where the AirPods are right now.</summary>
internal sealed class LocationStrip : Grid
{
    private readonly Border _pc, _mac, _buds;
    private readonly TextBlock _pcLabel, _macLabel;
    private readonly Rectangle _line = new() { Height = 2, RadiusX = 1, RadiusY = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 22) };
    private readonly Grid _track = new();

    public LocationStrip()
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(128) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(128) });
        (_pc, _pcLabel) = Node("", "This PC", 0);
        (_mac, _macLabel) = Node(Fluent.IcLaptop, "Mac", 2);
        _line.Fill = Fluent.Subtle;
        _track.Children.Add(_line);
        _buds = new Border
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 22),
            Child = Fluent.Icon(Fluent.IcHeadphones, 14), RenderTransform = _budsSlide,
        };
        _track.Children.Add(_buds);
        _track.SizeChanged += (_, _) => PlaceBuds(false);
        SetColumn(_track, 1);
        Children.Add(_track);
    }

    private (Border, TextBlock) Node(string glyph, string label, int col)
    {
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var b = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(24), BorderThickness = new Thickness(1), Child = Fluent.Icon(glyph, 20) };
        var t = Fluent.Caption(label, true);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.TextAlignment = TextAlignment.Center;
        t.MaxHeight = 34;   // at most two lines
        t.Margin = new Thickness(0, 6, 0, 0);
        sp.Children.Add(b); sp.Children.Add(t);
        SetColumn(sp, col);
        Children.Add(sp);
        return (b, t);
    }

    public void Set(string location, string macName, bool macOnline = true)
    {
        _macLabel.Text = macOnline ? macName : macName + "\noffline";
        _mac.Opacity = macOnline ? 1 : 0.5;
        void Paint(Border b, TextBlock t, bool on)
        {
            b.Background = on ? Fluent.Accent : Fluent.Card;
            b.BorderBrush = on ? Fluent.Accent : Fluent.CardStroke;
            ((TextBlock)b.Child).Foreground = on ? Fluent.OnAccent : Fluent.Text;
            t.Foreground = on ? Fluent.Text : Fluent.TextSecondary;
        }
        Paint(_pc, _pcLabel, location == "pc");
        Paint(_mac, _macLabel, location == "mac");
        _buds.Background = Fluent.Card;
        _buds.BorderBrush = location == "none" ? Fluent.CardStroke : Fluent.Accent;
        _buds.Opacity = location == "none" ? 0.6 : 1;
        bool moved = _location != null && _location != location;
        _location = location;
        PlaceBuds(moved);
    }

    private readonly TranslateTransform _budsSlide = new();
    private string? _location;

    private void PlaceBuds(bool animate)
    {
        double w = _track.ActualWidth;
        if (w <= 0) return;
        double x = _location == "pc" ? 8 : _location == "mac" ? w - 32 - 8 : (w - 32) / 2;
        Motion.To(_budsSlide, TranslateTransform.XProperty, x, animate ? 520 : 0);
    }
}


/// <summary>Small, consistent animations (Windows 11 style: quick, eased, never bouncy).</summary>
internal static class Motion
{
    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };
    private static readonly IEasingFunction Smooth = new QuinticEase { EasingMode = EasingMode.EaseOut };

    public static void To(Animatable target, DependencyProperty p, double to, int ms)
    {
        if (ms <= 0) { target.BeginAnimation(p, null); target.SetValue(p, to); return; }
        target.BeginAnimation(p, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Smooth });
    }

    public static void To(UIElement target, DependencyProperty p, double to, int ms)
    {
        if (ms <= 0) { target.BeginAnimation(p, null); target.SetValue(p, to); return; }
        target.BeginAnimation(p, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Smooth });
    }

    public static WinColor ColorOf(Brush b) => b is SolidColorBrush s ? s.Color : Colors.Transparent;

    /// <summary>Fades a Border's background to a colour.</summary>
    public static void Fill(Border b, WinColor to, double opacity = 1)
    {
        if (b.Background is not SolidColorBrush br || br.IsFrozen) b.Background = br = new SolidColorBrush((b.Background as SolidColorBrush)?.Color ?? Colors.Transparent);
        if (opacity < 1) to = WinColor.FromArgb((byte)(to.A * opacity), to.R, to.G, to.B);
        br.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(160)) { EasingFunction = Ease });
    }

    /// <summary>New page: fades in and rises a few pixels.</summary>
    public static void PageIn(FrameworkElement page)
    {
        var t = new TranslateTransform(0, 14);
        page.RenderTransform = t;
        page.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = Ease });
        t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = Smooth });
    }

    /// <summary>Window opening: fade its content (top-level window opacity isn't reliable without layering).</summary>
    public static void FadeIn(Window w)
    {
        if (w.Content is UIElement c)
            c.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = Ease });
    }

    /// <summary>The nav selection pill grows from its centre.</summary>
    public static void GrowIn(FrameworkElement e)
    {
        var s = new ScaleTransform(1, 0.2);
        e.RenderTransformOrigin = new Point(0.5, 0.5);
        e.RenderTransform = s;
        s.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = Smooth });
    }

    /// <summary>Buttons: soften on hover, shrink slightly while pressed.</summary>
    public static void Pressable(ButtonBase b)
    {
        var s = new ScaleTransform(1, 1);
        b.RenderTransformOrigin = new Point(0.5, 0.5);
        b.RenderTransform = s;
        void Scale(double v, int ms)
        {
            s.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(v, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Ease });
            s.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(v, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Ease });
        }
        b.MouseEnter += (_, _) => b.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.86, TimeSpan.FromMilliseconds(140)));
        b.MouseLeave += (_, _) => { b.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180))); Scale(1, 160); };
        b.PreviewMouseLeftButtonDown += (_, _) => Scale(0.97, 90);
        b.PreviewMouseLeftButtonUp += (_, _) => Scale(1, 160);
    }

    // ---- smooth wheel scrolling ----

    private sealed class ScrollState
    {
        public double Set;                                  // the real scroll offset we last asked for
        public readonly TranslateTransform T = new();       // visual catch-up offset, animated back to 0
        public ScrollViewer? Owner;
        public int Gen;                                     // which glide is current (old Completed events are ignored)
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScrollViewer, ScrollState> Targets = new();

    // Overlay scroll bar: a slim rounded thumb on the right edge that thickens on hover, like Windows 11.
    private const string ScrollXaml = @"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollViewer'>
  <Grid Background='{TemplateBinding Background}'>
    <ScrollContentPresenter x:Name='PART_ScrollContentPresenter' ClipToBounds='True' CanContentScroll='{TemplateBinding CanContentScroll}' Margin='{TemplateBinding Padding}'/>
    <ScrollBar x:Name='PART_VerticalScrollBar' HorizontalAlignment='Right' Margin='0,6,2,6' Width='12' Orientation='Vertical' Cursor='Arrow'
               Maximum='{TemplateBinding ScrollableHeight}' ViewportSize='{TemplateBinding ViewportHeight}'
               Value='{Binding VerticalOffset, RelativeSource={RelativeSource TemplatedParent}, Mode=OneWay}'
               Visibility='{TemplateBinding ComputedVerticalScrollBarVisibility}'>
      <ScrollBar.Template>
        <ControlTemplate TargetType='ScrollBar'>
          <Grid Background='Transparent'>
            <Track x:Name='PART_Track' IsDirectionReversed='True'>
              <Track.Thumb>
                <Thumb>
                  <Thumb.Template>
                    <ControlTemplate TargetType='Thumb'>
                      <Grid Background='Transparent'>
                        <Border x:Name='b' Width='3' CornerRadius='1.5' HorizontalAlignment='Center' Background='#70808080'/>
                      </Grid>
                      <ControlTemplate.Triggers>
                        <Trigger Property='IsMouseOver' Value='True'>
                          <Setter TargetName='b' Property='Width' Value='6'/>
                          <Setter TargetName='b' Property='CornerRadius' Value='3'/>
                          <Setter TargetName='b' Property='Background' Value='#A0808080'/>
                        </Trigger>
                        <Trigger Property='IsDragging' Value='True'>
                          <Setter TargetName='b' Property='Width' Value='6'/>
                          <Setter TargetName='b' Property='CornerRadius' Value='3'/>
                          <Setter TargetName='b' Property='Background' Value='#C0808080'/>
                        </Trigger>
                      </ControlTemplate.Triggers>
                    </ControlTemplate>
                  </Thumb.Template>
                </Thumb>
              </Track.Thumb>
            </Track>
          </Grid>
        </ControlTemplate>
      </ScrollBar.Template>
    </ScrollBar>
  </Grid>
</ControlTemplate>";

    private static ControlTemplate? _scrollTemplate;
    private static ControlTemplate ScrollTemplate => _scrollTemplate ??= (ControlTemplate)System.Windows.Markup.XamlReader.Parse(ScrollXaml);

    /// <summary>
    /// A ScrollViewer with smooth wheel scrolling that never stutters: each wheel notch jumps the real offset
    /// straight to its destination (one layout pass), and a render-only TranslateTransform eases the picture
    /// there on WPF's animation clock. Touchpads follow your fingers 1:1; scroll bar and keyboard just work.
    /// </summary>
    public static ScrollViewer SmoothScroller(UIElement content)
    {
        var st = new ScrollState();
        var host = new Border { Child = content, RenderTransform = st.T };
        var sv = new ScrollViewer
        {
            Content = host, Template = ScrollTemplate,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            CanContentScroll = false, PanningMode = PanningMode.VerticalOnly, Focusable = false,
        };
        st.Owner = sv;
        Targets.Add(sv, st);

        sv.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;   // no whole-window bounce on touch screens

        sv.ScrollChanged += (_, e) =>
        {
            // Someone else moved it (scroll bar drag, keyboard, page change, content resize clamp): follow, stop easing.
            if (Math.Abs(e.VerticalOffset - st.Set) > 1.5) { st.Set = e.VerticalOffset; Settle(st); }
        };

        sv.PreviewMouseWheel += (_, e) =>
        {
            // Wheel over an open drop-down (its own window) belongs to the drop-down.
            if (e.OriginalSource is Visual v && PresentationSource.FromVisual(v) != PresentationSource.FromVisual(sv)) return;
            if (sv.ScrollableHeight <= 0) return;
            e.Handled = true;
            double max = sv.ScrollableHeight;
            if (e.Delta % 120 != 0)
            {
                // Precision touchpad: small deltas at a high rate with their own inertia. Apply directly.
                double here = st.Set - st.T.Y;
                Settle(st);
                st.Set = Math.Clamp(here - e.Delta, 0, max);
                sv.ScrollToVerticalOffset(st.Set);
                return;
            }
            GlideTo(st, Math.Clamp(st.Set - e.Delta / 120.0 * 110, 0, max));
        };
        return sv;
    }

    private static void GlideTo(ScrollState st, double target)
    {
        var sv = st.Owner!;
        double shown = st.Set - st.T.Y;                     // where the picture is right now
        if (Math.Abs(target - shown) < 0.5) return;
        st.Set = target;
        sv.ScrollToVerticalOffset(target);                  // real offset: straight to the end
        double px = VisualTreeHelper.GetDpi(sv).PixelsPerDip;
        double from = Math.Round((target - shown) * px) / px;
        int gen = ++st.Gen;
        TextOptions.SetTextHintingMode(sv, TextHintingMode.Animated);
        var a = new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        a.Completed += (_, _) => { if (gen == st.Gen) TextOptions.SetTextHintingMode(sv, TextHintingMode.Auto); };
        st.T.BeginAnimation(TranslateTransform.YProperty, a, HandoffBehavior.SnapshotAndReplace);
    }

    private static void Settle(ScrollState st)
    {
        st.Gen++;
        st.T.BeginAnimation(TranslateTransform.YProperty, null);
        st.T.Y = 0;
        if (st.Owner != null) TextOptions.SetTextHintingMode(st.Owner, TextHintingMode.Auto);
    }

    /// <summary>Jump to the top and forget any glide in progress (e.g. when switching pages).</summary>
    public static void ResetScroll(ScrollViewer sv)
    {
        if (Targets.TryGetValue(sv, out var st)) { Settle(st); st.Set = 0; }
        sv.ScrollToVerticalOffset(0);
    }
}
