using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using System.Drawing.Drawing2D;
using SoundBaton.Interop;

namespace SoundBaton;

internal sealed class TrayApp : ApplicationContext
{
    private readonly Settings _s;
    private readonly Engine _engine;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu = new();
    private readonly HotkeyWindow _hotkey;
    private readonly SynchronizationContext _ui;
    private readonly Icon _iconOn, _iconOff;
    private BatteryPopup? _popup;
    private Action? _balloonAction;
    private Updater? _updater;                  // what clicking the current notice does
    private AppWindow? _window;
    private SetupWindow? _setup;
    private DateTime _lastUiUpdate = DateTime.MinValue;

    public TrayApp(Settings settings, bool startHidden)
    {
        _s = settings;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _iconOn = Icons.Make(connected: true);
        _iconOff = Icons.Make(connected: false);

        _tray = new NotifyIcon { Icon = _iconOff, Visible = true, Text = "SoundBaton", ContextMenuStrip = _menu };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };
        _menu.Opening += (_, _) => BuildMenu();
        BuildMenu();

        _engine = new Engine(_s);
        _engine.StateChanged += () => _ui.Post(_ => UpdateTray(), null);
        _engine.ShowPopup += st => _ui.Post(_ => ShowBattery(force: false, st), null);
        _updater = new Updater(_s, () => _engine.ListeningNow);
        _updater.Notify += msg => _ui.Post(_ => { _balloonAction = null; _tray.ShowBalloonTip(4000, "SoundBaton", msg, ToolTipIcon.Info); }, null);
        _engine.Notify += msg => _ui.Post(_ => { _balloonAction = null; _tray.ShowBalloonTip(4000, "SoundBaton", msg, ToolTipIcon.Info); }, null);
        _engine.Offer += (msg, act) => _ui.Post(_ => { _balloonAction = act; _tray.ShowBalloonTip(8000, "SoundBaton", msg, ToolTipIcon.Info); }, null);
        _tray.BalloonTipClicked += (_, _) => { var a = _balloonAction; _balloonAction = null; a?.Invoke(); };
        _tray.BalloonTipClosed += (_, _) => _balloonAction = null;

        _hotkey = new HotkeyWindow(() => _engine.HotkeySwitch());
        if (_s.Hotkey && !_hotkey.Register())
            Log.Write("Ctrl+Alt+A is already used by another app; hotkey disabled");

        if (_engine.BleError != null)
            _tray.ShowBalloonTip(5000, "SoundBaton", "Bluetooth LE isn't available, so the battery display is off. Switching still works.", ToolTipIcon.Warning);

        Log.Write($"SoundBaton {typeof(TrayApp).Assembly.GetName().Version} started from {Environment.ProcessPath}. Device pattern '{_s.DeviceName}'.");
        Listen(Installer.QuitEventName, () => ExitThread());
        Listen(Installer.UnlinkQuitEventName, () =>
        {
            // Being uninstalled with "delete settings": tell the Mac to forget this PC, give that a moment, quit.
            if (_engine.Link.Paired) { Log.Write("uninstall: unlinking the Mac"); _engine.Link.Forget(); }
            Task.Delay(800).ContinueWith(_ => _ui.Post(_ => ExitThread(), null));
        });
        Listen(Installer.ShowEventName, () => ShowWindow());
        // Reinstalled with kept settings: the uninstaller took the startup entry away; put back your choice.
        if (_s.SetupDone && _s.StartAtSignIn == true && !Settings.StartWithWindows)
        {
            Settings.StartWithWindows = true;
            Log.Write("start with Windows: restored (your setting)");
        }
        if (!_s.SetupDone) ShowSetup();
        else if (!startHidden) ShowWindow();
    }

    /// <summary>Runs <paramref name="action"/> on the UI thread whenever another SoundBaton signals the named event.</summary>
    private void Listen(string name, Action action)
    {
        var ev = new EventWaitHandle(false, EventResetMode.AutoReset, name);
        var t = new Thread(() => { while (ev.WaitOne()) _ui.Post(_ => action(), null); }) { IsBackground = true, Name = name };
        t.Start();
    }

    private void ShowWindow(string? page = null)
    {
        if (!_s.SetupDone) { ShowSetup(); return; }
        if (_window == null)
        {
            _window = new AppWindow(_s, _engine, SetHotkey, ShowSetup, () => ExitThread());
            ElementHost.EnableModelessKeyboardInterop(_window);
        }
        _window.ShowAndFocus(page);
    }

    private void ShowSetup()
    {
        if (_setup is { IsVisible: true }) { _setup.Activate(); return; }
        _window?.Hide();
        _setup = new SetupWindow(_s, _engine, () => ShowWindow("home"));
        ElementHost.EnableModelessKeyboardInterop(_setup);
        _setup.Show();
        _setup.Activate();
    }

    private void SetHotkey(bool on)
    {
        if (on && !_hotkey.Register())
            _tray.ShowBalloonTip(4000, "SoundBaton", "Ctrl+Alt+A is already used by another app.", ToolTipIcon.Warning);
        if (!on) _hotkey.Unregister();
    }

    private bool _exiting;

    private void UpdateTray()
    {
        if (_exiting) return;   // callbacks can still be queued while we shut down
        if (DateTime.UtcNow - _lastUiUpdate < TimeSpan.FromMilliseconds(500)) return;
        _lastUiUpdate = DateTime.UtcNow;

        bool on = _engine.Connected;
        _tray.Icon = on ? _iconOn : _iconOff;
        string name = LinkText.ShowName(_engine.Endpoint?.DeviceName ?? _s.DeviceName);
        string text = $"{name}: {(on ? "connected" : _engine.Endpoint == null ? "not paired" : "not connected")}";
        if (_engine.Pods is { } p) text += "\n" + p.Summary();
        _tray.Text = text.Length > 127 ? text[..127] : text;
        _popup?.UpdateStatus(_engine.Pods, on);
    }

    private void BuildMenu()
    {
        _menu.Items.Clear();
        bool on = _engine?.Connected == true;
        var ep = _engine?.Endpoint;

        _menu.Items.Add(new ToolStripMenuItem("Open SoundBaton", null, (_, _) => ShowWindow()) { Font = new Font(_menu.Font, FontStyle.Bold) });
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(new ToolStripMenuItem($"{LinkText.ShowName(ep?.DeviceName ?? _s.DeviceName)} — {(on ? "connected" : ep == null ? "not paired" : "not connected")}") { Enabled = false });
        if (_engine?.Pods is { } pods)
            _menu.Items.Add(new ToolStripMenuItem($"{pods.ModelName}:  {pods.Summary()}") { Enabled = false });
        _menu.Items.Add(new ToolStripSeparator());

        if (_engine?.CanSendToMac == true)
            _menu.Items.Add(new ToolStripMenuItem($"Send to {_engine.Link.MacName}", null, (_, _) => _engine!.SendToMac())
            { ShortcutKeyDisplayString = _s.Hotkey ? "Ctrl+Alt+A" : null, Font = new Font(_menu.Font, FontStyle.Bold) });
        _menu.Items.Add(new ToolStripMenuItem(on ? "Disconnect" : "Connect", null, (_, _) => _engine!.Toggle("tray menu"))
        { ShortcutKeyDisplayString = _s.Hotkey && _engine?.CanSendToMac != true ? "Ctrl+Alt+A" : null, Enabled = ep != null });

        var lockMenu = new ToolStripMenuItem("Keep AirPods on");
        foreach (var (v, t) in new[] { ("off", "Automatic (last to play)"), ("pc", "This PC"), ("mac", "Mac") })
            lockMenu.DropDownItems.Add(new ToolStripMenuItem(t, null, (_, _) => _engine!.SetLock(v)) { Checked = _engine?.LockTo == v });
        _menu.Items.Add(lockMenu);
        _menu.Items.Add(Toggle("Switch to this PC when it plays sound", _s.AutoSwitch, v => _s.AutoSwitch = v));

        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Settings…", null, (_, _) => ShowWindow("settings"));
        _menu.Items.Add("Quit SoundBaton", null, (_, _) => ExitThread());
    }

    private ToolStripMenuItem Toggle(string text, bool value, Action<bool> set) =>
        new(text, null, (_, _) => { set(!value); _s.Save(); }) { Checked = value };

    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write($"open {target}: {ex.Message}"); }
    }

    private void ShowBattery(bool force, PodStatus? st = null)
    {
        st ??= _engine.Pods;
        if (st == null && !force) return;
        if (_popup == null || _popup.IsDisposed)
        {
            _popup = new BatteryPopup(() => _engine.Toggle("battery pop-up"));
        }
        _popup.UpdateStatus(st, _engine.Connected);
        _popup.ShowNearTray();
    }

    protected override void ExitThreadCore()
    {
        Log.Write("SoundBaton quitting");
        _exiting = true;
        _hotkey.Dispose();
        _window?.Close();
        _setup?.Close();
        _engine.Dispose();
        _updater?.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        base.ExitThreadCore();
    }
}

/// <summary>Receives the global Ctrl+Alt+A hotkey.</summary>
internal sealed class HotkeyWindow : NativeWindow, IDisposable
{
    private const int WM_HOTKEY = 0x0312, Id = 0xB0D;
    private readonly Action _onHotkey;
    private bool _registered;

    public HotkeyWindow(Action onHotkey)
    {
        _onHotkey = onHotkey;
        CreateHandle(new CreateParams());
    }

    public bool Register() => _registered = Native.RegisterHotKey(Handle, Id, 0x1 /*Alt*/ | 0x2 /*Ctrl*/ | 0x4000 /*NoRepeat*/, 0x41 /*A*/);

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && m.WParam == Id) _onHotkey();
        base.WndProc(ref m);
    }

    public void Unregister()
    {
        if (_registered) Native.UnregisterHotKey(Handle, Id);
        _registered = false;
    }

    public void Dispose()
    {
        Unregister();
        DestroyHandle();
    }
}

internal static class Icons
{
    /// <summary>The app icon at the tray's size (from the multi-size .ico, made from the SoundBaton logo).</summary>
    public static Icon Make(bool connected)
    {
        if (Art.IcoBytes != null)
        {
            try { return new Icon(new MemoryStream(Art.IcoBytes), SystemInformation.SmallIconSize); }
            catch (Exception ex) { Log.Write($"tray icon: {ex.Message}"); }
        }
        return (Icon)SystemIcons.Application.Clone();
    }
}
