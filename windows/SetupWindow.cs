using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static SoundBaton.Fluent;

namespace SoundBaton;

/// <summary>First-run setup: welcome → headphones → link the Mac → preferences → done.</summary>
internal sealed class SetupWindow : Window
{
    private readonly Settings _s;
    private readonly Engine _engine;
    private readonly Action _finished;
    private readonly ContentControl _page = new();
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _back, _next;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _step;
    private const int Steps = 5;
    private Action _refresh = () => { };
    private bool _pairing;

    public SetupWindow(Settings s, Engine engine, Action finished)
    {
        _s = s; _engine = engine; _finished = finished;
        Title = "Set up SoundBaton";
        Icon = Art.WindowIcon;
        UseLayoutRounding = true;
        Width = 760; Height = 620; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = Fluent.Font;
        Foreground = Fluent.Text;
        ApplyBackdrop(this);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _page.Margin = new Thickness(48, 32, 48, 12);
        root.Children.Add(_page);

        var footer = new Grid { Margin = new Thickness(24, 12, 24, 20) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _back = Fluent.Button("Back", () => Go(_step - 1));
        _back.MinWidth = 100;
        footer.Children.Add(_back);
        _dots.HorizontalAlignment = HorizontalAlignment.Center;
        Grid.SetColumn(_dots, 1); footer.Children.Add(_dots);
        _next = Fluent.Button("Next", Next, accent: true);
        _next.MinWidth = 120;
        Grid.SetColumn(_next, 2); footer.Children.Add(_next);
        Grid.SetRow(footer, 1);
        root.Children.Add(footer);
        Content = root;

        Action onState = () => Dispatcher.BeginInvoke(() => _refresh());
        _engine.StateChanged += onState;
        _timer.Tick += (_, _) => _refresh();
        _timer.Start();
        // Each run of the setup guide is a new window: let go of the engine when it closes.
        Closed += (_, _) => { _timer.Stop(); _engine.StateChanged -= onState; };
        Go(0);
    }

    private void Next()
    {
        if (_step == Steps - 1)
        {
            _s.SetupDone = true;
            _s.Save();
            Log.Write("setup finished");
            Close();
            _finished();
            return;
        }
        Go(_step + 1);
    }

    private void Go(int step)
    {
        if (step < 0 || step >= Steps || _pairing) return;
        _step = step;
        _refresh = () => { };
        _page.Content = step switch
        {
            0 => Welcome(),
            1 => Headphones(),
            2 => Mac(),
            3 => Preferences(),
            _ => Done(),
        };
        _page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        _back.Visibility = step == 0 ? Visibility.Hidden : Visibility.Visible;
        SetNext(step == Steps - 1 ? "Finish" : step == 0 ? "Get started" : "Next");
        _dots.Children.Clear();
        for (int i = 0; i < Steps; i++)
            _dots.Children.Add(new Border { Width = i == step ? 18 : 6, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(3, 0, 3, 0), Background = i == step ? Accent : TextTertiary });
        _refresh();
    }

    private void SetNext(string text) => _next.Content = text;

    private static StackPanel Header(string glyph, string title, string subtitle)
    {
        var sp = new StackPanel();
        var icon = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(12), Background = Card, BorderBrush = CardStroke, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, Child = Icon(glyph, 26, Accent) };
        sp.Children.Add(icon);
        var t = Title(title); t.Margin = new Thickness(0, 18, 0, 6); sp.Children.Add(t);
        var st = T(subtitle, 14, color: TextSecondary, wrap: true); st.Margin = new Thickness(0, 0, 0, 22); sp.Children.Add(st);
        return sp;
    }

    private static UIElement Feature(string glyph, string title, string text)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var i = Icon(glyph, 20, Accent); i.HorizontalAlignment = HorizontalAlignment.Left; i.VerticalAlignment = VerticalAlignment.Top;
        g.Children.Add(i);
        var sp = new StackPanel(); sp.Children.Add(BodyStrong(title)); sp.Children.Add(Caption(text));
        Grid.SetColumn(sp, 1); g.Children.Add(sp);
        return g;
    }

    private UIElement Welcome()
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        var sp = new StackPanel();
        var t = Title("Welcome to SoundBaton"); sp.Children.Add(t);
        var st = T("Your AirPods, shared smoothly between this PC and your Mac.", 14, color: TextSecondary, wrap: true); st.Margin = new Thickness(0, 6, 0, 26); sp.Children.Add(st);
        sp.Children.Add(Feature(IcSwitch, "Automatic switching", "Start playing on either computer and the AirPods come to it, like iPhone\u00a0↔\u00a0Mac."));
        sp.Children.Add(Feature(IcPhone, "iPhone calls come first", "When your iPhone rings they go to your Mac and iPhone, then come back and playback resumes."));
        sp.Children.Add(Feature(IcLock, "Lock when you want", "Keep them on one computer, whatever the other one plays."));
        sp.Children.Add(Feature(IcBattery, "Battery at a glance", "Left, right and case, right here and above the clock."));
        g.Children.Add(sp);
        var art = Art.EarbudsImage(200);
        art.VerticalAlignment = VerticalAlignment.Center; art.HorizontalAlignment = HorizontalAlignment.Center;
        Grid.SetColumn(art, 1); g.Children.Add(art);
        return g;
    }

    private UIElement Headphones()
    {
        var sp = Header(IcHeadphones, "Choose your AirPods", "SoundBaton works with Apple AirPods. They need to be paired with this PC. If they aren't yet: open the case, hold its button until the light flashes white, then pair them in Bluetooth settings.");
        var list = new StackPanel();
        sp.Children.Add(list);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        row.Children.Add(Fluent.Button("Open Bluetooth settings", () => Open("ms-settings:bluetooth"), glyph: IcBluetooth));
        var refresh = Fluent.Button("Refresh", () => Fill(), glyph: IcRefresh); refresh.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(refresh);
        sp.Children.Add(row);

        void Fill()
        {
            list.Children.Clear();
            List<string> names;
            try { names = BluetoothAudio.ListAirPods(); }
            catch { names = new(); }
            if (names.Count > 0 && BluetoothAudio.Managed(names, _s.DeviceName) == null)
            {
                _s.DeviceName = names[0];
                _s.Save();
            }
            if (names.Count == 0) list.Children.Add(CardBox(Caption("No AirPods are paired with this PC yet. SoundBaton is made for AirPods only: every generation, including AirPods Pro and AirPods Max. Beats and other headphones aren't supported.")));
            var managed = BluetoothAudio.Managed(names, _s.DeviceName);
            foreach (var n in names)
            {
                bool on = n == managed;
                var card = SettingCard(IcHeadphones, LinkText.ShowName(n), on ? "Selected" : "", Icon(on ? IcCheck : "", 14, Accent));
                card.Cursor = Cursors.Hand;
                card.BorderBrush = on ? Accent : CardStroke;
                card.MouseLeftButtonUp += (_, _) => { _s.DeviceName = n; _s.Save(); Fill(); };
                list.Children.Add(card);
            }
            _next.IsEnabled = names.Count > 0;
        }
        Fill();
        return Motion.SmoothScroller(sp);
    }

    private UIElement Mac()
    {
        var sp = Header(IcLaptop, "Link your Mac", "Install SoundBaton on your Mac and open it. It shows up here. You'll confirm a 6-digit code on the Mac, so only your Mac can control this PC.");
        // How the two talk: chosen before linking, so linking itself already goes that way.
        var via = new Segmented(("auto", "Automatic"), ("wifi", "Wi-Fi"), ("bluetooth", "Bluetooth"));
        via.Width = 330; via.HorizontalAlignment = HorizontalAlignment.Right;
        via.Select(_s.LinkVia);
        via.Picked += v => { _engine.Link.SetVia(v); via.Select(v); };
        sp.Children.Add(SettingCard(IcLink, "Connect over", "Automatic works for most people: Bluetooth, or your network when Bluetooth can't reach.", via));
        var body = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        sp.Children.Add(body);
        string? shown = null;     // null, not "": "no Mac found yet" is the empty state and must still draw
        _refresh = () =>
        {
            var link = _engine.Link;
            if (_pairing) return;
            string state = link.Paired ? $"p{link.Connected}" : string.Join(",", link.Found.Select(f => f.Id));
            SetNext(link.Paired ? "Next" : "Skip for now");
            if (state == shown) return;
            shown = state;
            body.Children.Clear();
            if (link.Paired)
            {
                var ok = new StackPanel { Orientation = Orientation.Horizontal };
                ok.Children.Add(Icon(IcCheck, 20, Green));
                var t = BodyStrong($"Linked with {link.MacName}"); t.Margin = new Thickness(12, 0, 0, 0); ok.Children.Add(t);
                body.Children.Add(CardBox(ok));
            }
            else if (link.Found.Count == 0)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var ring = Icon(IcRefresh, 16, Accent);
                ring.RenderTransformOrigin = new Point(0.5, 0.5);
                var rot = new RotateTransform(); ring.RenderTransform = rot;
                rot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever });
                row.Children.Add(ring);
                var t = T("Looking for your Mac…", 14); t.Margin = new Thickness(12, 0, 0, 0); row.Children.Add(t);
                body.Children.Add(CardBox(row));
            }
            if (!link.Paired)          // once linked, the found Mac's "Link" button would only confuse
            foreach (var mac in link.Found)
                body.Children.Add(SettingCard(IcLaptop, mac.Name,
                    mac.EndPoint != null && mac.BleAddress != 0 ? "Found on this network and over Bluetooth"
                    : mac.EndPoint != null ? "Found on this network" : "Found over Bluetooth",
                    Fluent.Button("Link", () => Pair(mac, body), accent: true)));
        };
        _engine.Link.Refresh();
        return sp;
    }

    private async void Pair(FoundMac mac, StackPanel body)
    {
        _pairing = true;
        _next.IsEnabled = _back.IsEnabled = false;
        body.Children.Clear();
        var box = new StackPanel();
        var hint = T(_s.LinkVia != "wifi" ? "Connecting to your Mac over Bluetooth…" : "Connecting to your Mac…", 14, color: TextSecondary, wrap: true);
        box.Children.Add(hint);
        var code = T("", 48, FontWeights.SemiBold); code.FontFamily = new FontFamily("Cascadia Mono, Consolas"); code.Margin = new Thickness(0, 10, 0, 0);
        box.Children.Add(code);
        body.Children.Add(CardBox(box, new Thickness(24)));
        var error = await _engine.Link.PairAsync(mac, c => Dispatcher.BeginInvoke(() =>
        {
            code.Text = c[..3] + " " + c[3..];
            hint.Text = $"Check that {mac.Name} shows the same code, then click Link on the Mac.";
        }));
        _pairing = false;
        _next.IsEnabled = _back.IsEnabled = true;
        if (error != null) MessageBox.Show(this, error, "SoundBaton", MessageBoxButton.OK, MessageBoxImage.Information);
        Go(2);
    }

    private UIElement Preferences()
    {
        var sp = Header(IcSettings, "A few choices", "You can change these any time in SoundBaton › Settings.");
        // First setup: on by default. Running the guide again shows (and keeps) your current choice.
        if (!_s.SetupDone && !Settings.StartWithWindows) { Settings.StartWithWindows = true; _s.StartAtSignIn = true; _s.Save(); }
        var start = new FluentToggle(Settings.StartWithWindows);
        start.Toggled += v => { Settings.SetStartWithWindows(v, userChoice: true); _s.StartAtSignIn = v; _s.Save(); };
        sp.Children.Add(SettingCard(IcPower, "Start with Windows", "Recommended, so switching always works", start));
        var auto = new FluentToggle(_s.AutoSwitch); auto.Toggled += v => { _s.AutoSwitch = v; _s.Save(); };
        sp.Children.Add(SettingCard(IcSwitch, "Switch to this PC when it plays sound", "Whoever starts playing last gets the AirPods", auto));
        var call = new FluentToggle(_s.CallHandoff); call.Toggled += v => { _s.CallHandoff = v; _s.Save(); };
        sp.Children.Add(SettingCard(IcPhone, "Give AirPods to iPhone calls", "Needs the Mac link", call));
        return sp;
    }

    private UIElement Done()
    {
        var sp = Header(IcCheck, "You're all set", "SoundBaton runs in the system tray, next to the clock. Click its icon to open it.");
        sp.Children.Add(Feature(IcPlay, "Try it", "Play something on this PC while the AirPods are on your Mac. They come over in a few seconds."));
        sp.Children.Add(Feature(IcKeyboard, "Shortcut", "Ctrl+Alt+A sends the AirPods to your Mac, or brings them here."));
        sp.Children.Add(Feature(IcLock, "Lock", "Home › Keep AirPods on, to keep them on one computer."));
        return sp;
    }

    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write($"open {target}: {ex.Message}"); }
    }
}
