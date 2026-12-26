using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static SoundBaton.Fluent;

namespace SoundBaton;

/// <summary>The main SoundBaton window: Windows 11 style, Mica, navigation on the left.</summary>
internal sealed class AppWindow : Window
{
    private readonly Settings _s;
    private readonly Engine _engine;
    private readonly Action<bool> _setHotkey;
    private readonly Action _runSetup;
    private readonly Action _quit;
    private readonly ContentControl _page = new();
    private readonly ScrollViewer _scroll;
    private readonly List<(string key, Border item)> _nav = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Action _refresh = () => { };
    private string _current = "";

    public AppWindow(Settings s, Engine engine, Action<bool> setHotkey, Action runSetup, Action quit)
    {
        _s = s; _engine = engine; _setHotkey = setHotkey; _runSetup = runSetup; _quit = quit;
        Title = "SoundBaton";
        Icon = Art.WindowIcon;
        UseLayoutRounding = true;
        Width = 1000; Height = 700; MinWidth = 820; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = Fluent.Font;
        Foreground = Fluent.Text;
        ApplyBackdrop(this);

        _scroll = Motion.SmoothScroller(_page);
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // navigation pane
        var nav = new StackPanel { Margin = new Thickness(8, 12, 8, 12) };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 4, 0, 20) };
        brand.Children.Add(Art.Logo(24));
        var bt = T("SoundBaton", 15, FontWeights.SemiBold); bt.Margin = new Thickness(12, 0, 0, 0); bt.VerticalAlignment = VerticalAlignment.Center; brand.Children.Add(bt);
        nav.Children.Add(brand);
        nav.Children.Add(NavItem("home", IcHome, "Home"));
        nav.Children.Add(NavItem("settings", IcSettings, "Settings"));
        nav.Children.Add(NavItem("mac", IcLink, "Mac link"));
        nav.Children.Add(NavItem("help", IcHelp, "Help & about"));
        root.Children.Add(nav);

        // content
        var content = new Border
        {
            Background = Fluent.Dark ? new SolidColorBrush(Color.FromArgb(77, 58, 58, 58)) : new SolidColorBrush(Color.FromArgb(128, 255, 255, 255)),
            BorderBrush = CardStroke, BorderThickness = new Thickness(1, 1, 0, 0),
            CornerRadius = new CornerRadius(8, 0, 0, 0),
            Child = _scroll,
        };
        _page.Margin = new Thickness(40, 28, 40, 40);   // inside the scrolled content, so nothing gets clipped early
        Grid.SetColumn(content, 1);
        root.Children.Add(content);
        Content = root;

        _engine.StateChanged += () => Dispatcher.BeginInvoke(() => { if (IsVisible) _refresh(); });
        _timer.Tick += (_, _) => { if (IsVisible) _refresh(); };
        _timer.Start();
        Closing += (_, e) => { e.Cancel = true; Hide(); };   // keeps running in the tray
        Show("home");
    }

    private Pressable NavItem(string key, string glyph, string text)
    {
        var g = new Grid { Height = 36 };
        var pill = new Border { Width = 3, Height = 16, CornerRadius = new CornerRadius(2), Background = Accent, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Hidden };
        g.Children.Add(pill);
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(Icon(glyph, 16));
        var t = T(text, 14); t.Margin = new Thickness(14, 0, 0, 0); sp.Children.Add(t);
        g.Children.Add(sp);
        var b = new Pressable(text) { CornerRadius = new CornerRadius(4), Child = g, Margin = new Thickness(0, 2, 0, 2), Tag = pill };
        b.Background = new SolidColorBrush(Colors.Transparent);
        b.MouseEnter += (_, _) => { if (_current != key) Motion.Fill(b, Motion.ColorOf(Subtle), 0.6); };
        b.MouseLeave += (_, _) => { if (_current != key) Motion.Fill(b, Colors.Transparent); };
        b.Invoked += () => Show(key);
        _nav.Add((key, b));
        return b;
    }

    public void Show(string key)
    {
        _current = key;
        foreach (var (k, b) in _nav)
        {
            Motion.Fill(b, k == key ? Motion.ColorOf(Subtle) : Colors.Transparent);
            var pill = (Border)b.Tag;
            pill.Visibility = k == key ? Visibility.Visible : Visibility.Hidden;
            if (k == key) Motion.GrowIn(pill);
        }
        _scroll.ScrollToVerticalOffset(0);   // each page starts at the top
        Motion.ResetScroll(_scroll);
        _page.Content = key switch
        {
            "settings" => SettingsPage(),
            "mac" => MacPage(),
            "help" => HelpPage(),
            _ => HomePage(),
        };
        Motion.PageIn(_page);
        _refresh();
    }

    public void ShowAndFocus(string? page = null)
    {
        if (page != null) Show(page); else _refresh();
        bool wasHidden = !IsVisible;
        Show();
        if (wasHidden) Motion.FadeIn(this);
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private string Location() =>
        _engine.Connected ? "pc" : _engine.Link.Connected && _engine.MacState?.HasAirPods == true ? "mac" : "none";

    // ---------------- Home ----------------

    private UIElement HomePage()
    {
        var page = new StackPanel { MaxWidth = 1000 };
        page.Children.Add(Title("Home"));

        // hero card
        var hero = new Grid();
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var art = Art.EarbudsImage(164);
        art.HorizontalAlignment = HorizontalAlignment.Center; art.VerticalAlignment = VerticalAlignment.Center;
        hero.Children.Add(art);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = T("", 24, FontWeights.SemiBold);
        var status = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center };
        var statusText = T("", 14, color: TextSecondary); statusText.Margin = new Thickness(8, 0, 0, 0);
        status.Children.Add(dot); status.Children.Add(statusText);
        info.Children.Add(name); info.Children.Add(status);

        var gauges = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 20, 0, 0) };
        var left = new BatteryGauge("Left"); var right = new BatteryGauge("Right"); var box = new BatteryGauge("Case");
        gauges.Children.Add(left); gauges.Children.Add(right); gauges.Children.Add(box);
        info.Children.Add(gauges);
        var batterySource = Caption("", false); batterySource.Margin = new Thickness(0, 10, 0, 0);
        info.Children.Add(batterySource);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 20, 0, 0) };
        var connect = Fluent.Button("Connect", () => { _engine.Toggle(); _refresh(); }, accent: true, glyph: IcBluetooth);
        connect.MinWidth = 180;
        buttons.Children.Add(connect);
        var send = Fluent.Button("Send to Mac", () => { _engine.SendToMac(); _refresh(); }, glyph: IcLaptop);
        send.MinWidth = 150; send.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(send);
        info.Children.Add(buttons);
        Grid.SetColumn(info, 1);
        hero.Children.Add(info);
        var strip = new LocationStrip { Margin = new Thickness(0, 20, 0, 0) };
        var heroStack = new StackPanel();
        heroStack.Children.Add(hero);
        heroStack.Children.Add(new Border { Height = 1, Background = Divider, Margin = new Thickness(0, 24, 0, 0) });
        heroStack.Children.Add(strip);
        var heroCard = CardBox(heroStack, new Thickness(28, 24, 28, 22));
        heroCard.Margin = new Thickness(0, 20, 0, 0);
        page.Children.Add(heroCard);

        // lock
        page.Children.Add(SectionHeader("Keep AirPods on"));
        var seg = new Segmented(("off", "Automatic"), ("pc", "This PC"), ("mac", "Mac"));
        seg.Picked += v => { _engine.SetLock(v, "Home page"); _refresh(); };
        var lockHint = Caption("");
        lockHint.Margin = new Thickness(0, 10, 0, 0);
        var lockStack = new StackPanel(); lockStack.Children.Add(seg); lockStack.Children.Add(lockHint);
        page.Children.Add(CardBox(lockStack));

        // mac link summary
        page.Children.Add(SectionHeader("Your Mac"));
        var macText = T("", 14);
        var macHint = Caption("");
        var macRow = new Grid();
        macRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        macRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        macRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var mi = Icon(IcLaptop, 18); mi.HorizontalAlignment = HorizontalAlignment.Left; macRow.Children.Add(mi);
        var mt = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; mt.Children.Add(macText); mt.Children.Add(macHint);
        Grid.SetColumn(mt, 1); macRow.Children.Add(mt);
        var macBtn = Fluent.Button("Open", () => Show("mac"));
        Grid.SetColumn(macBtn, 2); macRow.Children.Add(macBtn);
        page.Children.Add(CardBox(macRow));

        _refresh = () =>
        {
            var ep = _engine.Endpoint;
            var pods = _engine.Pods;
            var loc = Location();
            name.Text = LinkText.ShowName(ep?.DeviceName ?? _s.DeviceName);
            (dot.Fill, statusText.Text) = ep == null ? (Orange, "Not paired with this PC")
                : loc == "pc" ? (Green, "Connected to this PC")
                : loc == "mac" ? (Accent, $"On {_engine.Link.MacName}")
                : (TextTertiary, "Not connected");
            if (loc != "pc" && !_engine.Busy && _engine.RecentConnectProblem is { Length: > 0 } problem)
                (dot.Fill, statusText.Text) = (Orange, problem);

            var mac = _engine.MacState;
            bool macBattery = loc == "mac" && mac != null && (mac.Left >= 0 || mac.Right >= 0);
            if (macBattery)
            {
                left.Set(mac!.Left >= 0 ? mac.Left : null); right.Set(mac.Right >= 0 ? mac.Right : null); box.Set(mac.Case >= 0 ? mac.Case : null);
                batterySource.Text = $"Battery as reported by {_engine.Link.MacName}";
            }
            else
            {
                left.Set(pods?.Left, pods?.LeftCharging ?? false, pods?.LeftInEar ?? false);
                right.Set(pods?.Right, pods?.RightCharging ?? false, pods?.RightInEar ?? false);
                box.Set(pods?.Case, pods?.CaseCharging ?? false);
                var age = pods == null ? TimeSpan.Zero : DateTime.UtcNow - pods.SeenAt;
                // Not connected here: the levels come from the AirPods' own broadcast, so say so.
                string where = loc == "pc" ? "Battery" : "Battery (nearby, not connected)";
                batterySource.Text = pods == null ? "Open the case near this PC to see the battery."
                    : age < TimeSpan.FromSeconds(90) ? $"{where}: live" : $"{where}: updated {(int)age.TotalMinutes} min ago";
            }

            Fluent.SetLabel(connect, _engine.Busy ? "Working…" : _engine.Connected ? "Disconnect" : loc == "mac" ? "Bring them to this PC" : "Connect to this PC");
            connect.IsEnabled = ep != null && !_engine.Busy;
            send.Visibility = _engine.CanSendToMac ? Visibility.Visible : Visibility.Collapsed;
            // "Send to Mac": the Mac's own name can be long enough to cut the button off.
            Fluent.SetLabel(send, "Send to Mac", $"Send to {_engine.Link.MacName}");
            send.ToolTip = $"Send the AirPods to {_engine.Link.MacName}";

            strip.Set(loc, _engine.Link.Paired ? _engine.Link.MacName : "Mac", !_engine.Link.Paired || _engine.Link.Connected);
            seg.Select(_engine.LockTo);
            lockHint.Text = _engine.LockTo == "off" ? "Whichever computer starts playing last gets them."
                : $"They stay on {(_engine.LockTo == "pc" ? "this PC" : _engine.Link.MacName)}, even if the other one plays. iPhone calls still take them and give them back.";

            macText.Text = _engine.Link.Paired ? _engine.Link.MacName : "Not linked";
            macHint.Text = _engine.Link.Paired && !_engine.Link.Connected ? _engine.Link.OfflineHint() : LinkText.WithoutName(_engine.Link.Status, _engine.Link.MacName);
        };
        return page;
    }

    private static TextBlock SectionHeader(string text)
    {
        var t = BodyStrong(text);
        t.Margin = new Thickness(0, 28, 0, 8);
        return t;
    }

    // ---------------- Settings ----------------

    private UIElement SettingsPage()
    {
        var page = new StackPanel { MaxWidth = 1000 };
        page.Children.Add(Title("Settings"));
        page.Children.Add(SectionHeader("Switching"));
        FluentToggle Tog(bool v, Action<bool> set) { var t = new FluentToggle(v); t.Toggled += x => { set(x); _s.Save(); }; return t; }
        page.Children.Add(SettingCard(IcSwitch, "Switch to this PC when it plays sound", "When they're in your ears. Whoever starts playing last gets them", Tog(_s.AutoSwitch, v => _s.AutoSwitch = v)));
        page.Children.Add(SettingCard(IcPause, "Pause when the AirPods move away", "What was playing through them stops, instead of carrying on through the speakers", Tog(_s.PauseWhenTakenAway, v => _s.PauseWhenTakenAway = v)));
        page.Children.Add(SettingCard(IcPhone, "Give AirPods to iPhone calls", "Through your Mac. They come back when the call ends", Tog(_s.CallHandoff, v => _s.CallHandoff = v)));
        page.Children.Add(SettingCard(IcClock, "Release after 5 minutes of silence", "Makes it easy for your Mac or iPhone to take them", Tog(_s.IdleDisconnectMinutes > 0, v => _s.IdleDisconnectMinutes = v ? 5 : 0)));

        page.Children.Add(SettingCard(IcInfo, "Switch notices", "A small notice when the AirPods switch, can't switch, or your Mac is using them", Tog(_s.SwitchNotices, v => _s.SwitchNotices = v)));

        // Apps whose sound never takes the AirPods (emulators and virtual machines always are).
        page.Children.Add(SectionHeader("Ignored apps"));
        var ignoredList = new StackPanel();
        void FillIgnored()
        {
            ignoredList.Children.Clear();
            foreach (var app in _s.IgnoredApps.ToList())
                ignoredList.Children.Add(SettingCard(IcApp, LinkText.AppName(app), "Its sound never takes the AirPods to this PC",
                    Fluent.Button("Remove", () => { _engine.SetIgnoredApps(_s.IgnoredApps.Where(x => x != app).ToList()); FillIgnored(); })));
            var last = _engine.LastTriggerApp;
            if (!string.IsNullOrEmpty(last) && !_s.IgnoredApps.Contains(last.ToLowerInvariant()))
                ignoredList.Children.Add(SettingCard(IcApp, LinkText.AppName(last), "Last app that took the AirPods to this PC",
                    Fluent.Button("Ignore", () => { _engine.SetIgnoredApps(_s.IgnoredApps.Append(last).ToList()); FillIgnored(); })));
            if (ignoredList.Children.Count == 0)
                ignoredList.Children.Add(CardBox(Caption("None yet. Emulators and virtual machines are always ignored. When an app takes the AirPods that shouldn't, you can ignore it here.")));
        }
        FillIgnored();
        page.Children.Add(ignoredList);

        page.Children.Add(SectionHeader("This PC"));
        page.Children.Add(SettingCard(IcWarning, "Low battery notice", "When an AirPod drops to 10%", Tog(_s.LowBatteryAlert, v => _s.LowBatteryAlert = v)));
        page.Children.Add(Notices.WindowsAllows()
            ? SettingCard(IcBell, "Notifications", "Shown in the corner of the screen. None? Check Do not disturb",
                Fluent.Button("Send a test", () => _engine.TestNotice()))
            : SettingCard(IcBell, "Windows notifications are off", "Turn them on, or SoundBaton's notices won't show",
                Fluent.Button("Open settings", () => Notices.OpenSettings(), accent: true)));
        page.Children.Add(SettingCard(IcKeyboard, "Ctrl+Alt+A switches the AirPods", "From any app: sends them to your Mac, or brings them here", Tog(_s.Hotkey, v => { _s.Hotkey = v; _setHotkey(v); })));
        var startup = new FluentToggle(Settings.StartWithWindows);
        startup.Toggled += v => { Settings.SetStartWithWindows(v, userChoice: true); _s.StartAtSignIn = v; _s.Save(); };
        page.Children.Add(SettingCard(IcPower, "Start with Windows", "Runs quietly in the system tray", startup));

        page.Children.Add(SectionHeader("AirPods"));
        var list = new StackPanel();
        void Fill()
        {
            list.Children.Clear();
            List<string> names;
            try { names = BluetoothAudio.ListAirPods(); }
            catch { names = new(); }
            if (names.Count == 0) list.Children.Add(CardBox(Caption("No AirPods are paired with this PC yet. SoundBaton is made for AirPods only: every generation, including AirPods Pro and AirPods Max. Beats and other headphones aren't supported.")));
            var managed = BluetoothAudio.Managed(names, _s.DeviceName);
            foreach (var n in names)
            {
                bool on = n == managed;
                var check = Icon(on ? IcCheck : "", 16, Accent); check.Width = 40; check.TextAlignment = TextAlignment.Center;
                var card = SettingCard(IcHeadphones, LinkText.ShowName(n), on ? "SoundBaton manages these" : "", check);
                card.Cursor = Cursors.Hand;
                card.MouseLeftButtonUp += (_, _) => { _s.DeviceName = n; _s.Save(); Fill(); };
                list.Children.Add(card);
            }
        }
        Fill();
        page.Children.Add(list);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        row.Children.Add(Fluent.Button("Refresh", Fill, glyph: IcRefresh));
        var pair = Fluent.Button("Pair AirPods", () => Open("ms-settings:bluetooth"), glyph: IcBluetooth);
        pair.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(pair);
        page.Children.Add(row);
        _refresh = () => { };
        return page;
    }

    // ---------------- Mac link ----------------

    private UIElement MacPage()
    {
        var page = new StackPanel { MaxWidth = 1000 };
        page.Children.Add(Title("Mac link"));
        var intro = Caption("SoundBaton on your Mac and this PC hand the AirPods to each other, share the lock and the battery, and the Mac tells this PC when your iPhone rings.");
        intro.Margin = new Thickness(0, 8, 0, 0);
        page.Children.Add(intro);

        // Wi-Fi or Bluetooth: shared with the Mac, so changing it on either side switches both.
        var via = new Segmented(("auto", "Automatic"), ("wifi", "Wi-Fi"), ("bluetooth", "Bluetooth"));
        via.Width = 330; via.HorizontalAlignment = HorizontalAlignment.Right;
        var viaHint = Caption("");
        void ShowVia()
        {
            via.Select(_s.LinkVia);
            viaHint.Text = _s.LinkVia == "auto"
                ? "Uses Bluetooth, or your network when Bluetooth can't reach. Nothing to set up."
                : _s.LinkVia == "bluetooth"
                ? "Talks to the Mac directly over Bluetooth, no Wi-Fi needed. Keep the two within Bluetooth range (they already are when they share AirPods)."
                : "Both computers need to be on the same network.";
        }
        via.Picked += v => { _engine.Link.SetVia(v); ShowVia(); };
        ShowVia();
        var viaCard = SettingCard(IcLink, "Connect over", "", via);
        // The note goes inside the card, like the one under Keep AirPods on.
        var viaInner = (Grid)viaCard.Child;
        viaCard.Child = null;
        var viaStack = new StackPanel();
        viaStack.Children.Add(viaInner);
        viaHint.Margin = new Thickness(44, 8, 0, 0);
        viaStack.Children.Add(viaHint);
        viaCard.Child = viaStack;
        viaCard.Margin = new Thickness(0, 20, 0, 0);
        page.Children.Add(viaCard);

        var body = new StackPanel { Margin = new Thickness(0, 20, 0, 0) };
        page.Children.Add(body);
        var security = SettingCard(IcShield, "Secure link",
            "You approve the link once on the Mac by checking a 6-digit code. After that every message is encrypted and checked, so nothing else on your network can control SoundBaton. The key is stored encrypted for your Windows account.",
            new Border());
        security.Margin = new Thickness(0, 4, 0, 4);
        page.Children.Add(security);

        string shown = "";
        _refresh = () =>
        {
            var link = _engine.Link;
            string state = (link.Paired ? $"paired:{link.MacName}:{link.Connected}:{link.Via}" : $"found:{string.Join(",", link.Found.Select(f => f.Id))}") + _s.LinkVia;
            ShowVia();
            if (state == shown && !_pairing) { return; }
            if (_pairing) return;
            shown = state;
            body.Children.Clear();
            if (link.Paired)
            {
                var forget = Fluent.Button("Unlink", () =>
                {
                    if (MessageBox.Show(this, $"Unlink {link.MacName}? You can link again any time.", "SoundBaton", MessageBoxButton.OKCancel) == MessageBoxResult.OK)
                    { link.Forget(); shown = ""; _refresh(); }
                }, glyph: IcDelete);
                body.Children.Add(SettingCard(IcLaptop, link.MacName, LinkText.WithoutName(link.Status, link.MacName), forget));
            }
            else
            {
                if (link.Found.Count == 0)
                {
                    var search = new StackPanel();
                    search.Children.Add(BodyStrong("Looking for your Mac…"));
                    search.Children.Add(Caption(_s.LinkVia != "wifi" ? "Open SoundBaton on your Mac and keep it nearby. It appears here by itself (searching over Bluetooth)." : "Open SoundBaton on your Mac (same Wi-Fi). It appears here by itself."));
                    var again = Fluent.Button("Search again", () => link.Refresh(), glyph: IcRefresh);
                    again.HorizontalAlignment = HorizontalAlignment.Left; again.Margin = new Thickness(0, 12, 0, 0);
                    search.Children.Add(again);
                    body.Children.Add(CardBox(search));
                }
                foreach (var mac in link.Found)
                    body.Children.Add(SettingCard(IcLaptop, mac.Name,
                        mac.EndPoint != null && mac.BleAddress != 0 ? "Found on this network and over Bluetooth"
                        : mac.EndPoint != null ? "Found on this network" : "Found over Bluetooth",
                        Fluent.Button("Link", () => StartPairing(mac, body), accent: true)));
            }
        };
        return page;
    }

    private bool _pairing;

    private async void StartPairing(FoundMac mac, StackPanel body)
    {
        _pairing = true;
        body.Children.Clear();
        var box = new StackPanel();
        box.Children.Add(Subtitle($"Linking with {mac.Name}"));
        var hint = Caption("Connecting…"); hint.Margin = new Thickness(0, 6, 0, 0);
        box.Children.Add(hint);
        var code = T("", 44, FontWeights.SemiBold); code.FontFamily = new FontFamily("Cascadia Mono, Consolas"); code.Margin = new Thickness(0, 14, 0, 0);
        box.Children.Add(code);
        body.Children.Add(CardBox(box, new Thickness(24)));
        var error = await _engine.Link.PairAsync(mac, c => Dispatcher.BeginInvoke(() =>
        {
            code.Text = c[..3] + " " + c[3..];
            hint.Text = $"On your Mac, check it shows the same code and click Link.";
        }));
        _pairing = false;
        if (error != null) MessageBox.Show(this, error, "SoundBaton", MessageBoxButton.OK, MessageBoxImage.Information);
        Show("mac");
    }

    // ---------------- Help ----------------

    private UIElement HelpPage()
    {
        var page = new StackPanel { MaxWidth = 1000 };
        page.Children.Add(Title("Help & about"));
        page.Children.Add(SectionHeader("How it works"));
        var how = new StackPanel();
        void Item(string glyph, string title, string text)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var i = Icon(glyph, 18, Accent); i.VerticalAlignment = VerticalAlignment.Top; i.HorizontalAlignment = HorizontalAlignment.Left; g.Children.Add(i);
            var sp = new StackPanel(); sp.Children.Add(BodyStrong(title)); sp.Children.Add(Caption(text));
            Grid.SetColumn(sp, 1); g.Children.Add(sp);
            how.Children.Add(g);
        }
        Item(IcPlay, "Start playing, get the AirPods", "With the AirPods in your ears, play something on this PC: they come over in 1–2 seconds, and the Mac pauses. Playing on the Mac brings them back. Your speakers and other headphones are never muted or changed.");
        Item(IcLock, "Lock them to one computer", "Home › Keep AirPods on. The other computer won't take them, even if it plays sound.");
        Item(IcPhone, "iPhone calls come first", "When your iPhone rings, the AirPods go to your Mac and iPhone. After the call they come back and what was playing resumes.");
        Item(IcKeyboard, "Shortcut", "Ctrl+Alt+A sends the AirPods to your Mac when they're here, or brings them here. Switching by hand turns Keep AirPods on back to Automatic.");
        page.Children.Add(CardBox(how, new Thickness(20, 20, 20, 6)));

        page.Children.Add(SectionHeader("Troubleshooting"));
        var check = new TextBox
        {
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = Fluent.Font, FontSize = 13, FontWeight = FontWeights.Normal,
            Background = Brushes.Transparent, Foreground = Fluent.TextSecondary, BorderThickness = new Thickness(0), Padding = new Thickness(0),
            Text = "Run check tests Bluetooth, sound detection and battery reading. Open the AirPods case next to the PC before you run it.",
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        Button? run = null;
        run = Fluent.Button("Run check", () =>
        {
            run!.IsEnabled = false; check.Text = "";
            check.FontFamily = new FontFamily("Cascadia Mono, Consolas"); check.FontSize = 12; check.Foreground = Fluent.Text;
            Task.Run(() =>
            {
                try { Diagnostics.Run(_s, 10, line => Dispatcher.BeginInvoke(() => check.AppendText(line + Environment.NewLine))); }
                catch (Exception ex) { Dispatcher.BeginInvoke(() => check.AppendText("ERROR: " + ex.Message)); }
                Dispatcher.BeginInvoke(() => run.IsEnabled = true);
            });
        }, accent: true, glyph: IcPlay);
        buttons.Children.Add(run);
        var copy = Fluent.Button("Copy", () => { if (check.Text.Length > 0) Clipboard.SetText(check.Text); }); copy.Margin = new Thickness(8, 0, 0, 0); buttons.Children.Add(copy);
        var log = Fluent.Button("Save diagnostics", () =>
        {
            try
            {
                var zip = Installer.SaveDiagnostics();
                check.Text = $"Saved {Path.GetFileName(zip)} to your Desktop. Attach it to an email to yvodiboina@gmail.com. It has no keys or passwords.";
                System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{zip}\"");
            }
            catch (Exception ex) { check.Text = "Couldn't save diagnostics: " + ex.Message; }
        }, glyph: IcDoc);
        log.Margin = new Thickness(8, 0, 0, 0); buttons.Children.Add(log);
        var setup = Fluent.Button("Setup guide", _runSetup); setup.Margin = new Thickness(8, 0, 0, 0); buttons.Children.Add(setup);
        var tb = new StackPanel(); tb.Children.Add(buttons); tb.Children.Add(check);
        page.Children.Add(CardBox(tb));

        page.Children.Add(SectionHeader("Updates"));
        var up = Updater.Instance;
        var upStatus = Caption(up?.Status is { Length: > 0 } st ? st : Updater.Enabled ? "SoundBaton checks for new versions every few hours." : "Updates are off in this build.");
        var checkBtn = Fluent.Button("Check now", () => { if (up != null) _ = up.CheckAsync(manual: true); }, glyph: IcRefresh);
        checkBtn.IsEnabled = Updater.Enabled;
        if (up != null)
        {
            void Show() => Dispatcher.BeginInvoke(() => { if (up.Status.Length > 0) upStatus.Text = up.Status; });
            up.StatusChanged += Show;
            upStatus.Unloaded += (_, _) => up.StatusChanged -= Show;   // this page is made again each time it opens
        }
        var upToggle = new FluentToggle(_s.AutoUpdate);
        upToggle.Toggled += v => { _s.AutoUpdate = v; _s.Save(); };
        if (Updater.Enabled)   // a build without an update feed has nothing to switch on
            page.Children.Add(SettingCard(IcRefresh, "Install updates automatically", "Only releases signed by SoundBaton are installed. It waits until you're not listening", upToggle));
        var upRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        upRow.Children.Add(checkBtn);
        upStatus.Margin = new Thickness(12, 0, 0, 0); upStatus.VerticalAlignment = VerticalAlignment.Center;
        upRow.Children.Add(upStatus);
        page.Children.Add(upRow);

        page.Children.Add(SectionHeader("About"));
        var ver = typeof(AppWindow).Assembly.GetName().Version;
        var about = new StackPanel();
        // The build number tells test builds apart (release builds carry one too).
        var build = Version.TryParse(Log.FileVersion, out var fv) && fv.Revision > 0 ? $" (build {fv.Revision})" : "";
        about.Children.Add(BodyStrong($"SoundBaton {ver?.Major}.{ver?.Minor}.{ver?.Build}{build}"));
        about.Children.Add(Caption("A CodeHorizon product"));
        var where = Caption("Installed in"); where.Margin = new Thickness(0, 8, 0, 0); about.Children.Add(where);
        about.Children.Add(T(Installer.Dir, 13, wrap: true));
        var cfg = Caption("Settings file"); cfg.Margin = new Thickness(0, 6, 0, 0); about.Children.Add(cfg);
        about.Children.Add(T(Settings.FilePath, 13, wrap: true));
        var un = Fluent.Button("Uninstall SoundBaton", () =>
        {
            if (MessageBox.Show(this, "Remove SoundBaton from this PC? Your AirPods stay paired.", "SoundBaton", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            bool deleteData = MessageBox.Show(this, "Also delete your SoundBaton settings and the link to your Mac?\n\nChoose No to keep them for the next time you install SoundBaton.",
                "SoundBaton", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
            if (deleteData && _engine.Link.Paired) _engine.Link.Forget();   // so the Mac stops listing this PC
            Installer.Uninstall(_quit, deleteData);
        }, glyph: IcDelete);
        un.HorizontalAlignment = HorizontalAlignment.Left; un.Margin = new Thickness(0, 12, 0, 0);
        about.Children.Add(un);
        page.Children.Add(CardBox(about));
        _refresh = () => { };
        return page;
    }

    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write($"open {target}: {ex.Message}"); }
    }
}
