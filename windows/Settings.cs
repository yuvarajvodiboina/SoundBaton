using System.Text.Json;
using Microsoft.Win32;

namespace SoundBaton;

internal sealed class Settings
{
    /// <summary>Part of the Bluetooth device name to control, e.g. "AirPods" or "Alex's AirPods Pro".</summary>
    public string DeviceName { get; set; } = "AirPods";

    /// <summary>Connect the AirPods automatically when this PC starts playing sound.</summary>
    public bool AutoSwitch { get; set; } = true;

    /// <summary>How long an app must keep playing before switching. Windows system sounds never count.</summary>
    public double SwitchDelaySeconds { get; set; } = 0.25;

    /// <summary>Mute the PC speakers for the 2-3 s the Bluetooth reconnect takes, so sound doesn't blast out first.</summary>
    public bool MuteSpeakersWhileSwitching { get; set; } = true;

    /// <summary>Peak level (0..1) that counts as "playing".</summary>
    public float SoundThreshold { get; set; } = 0.003f;

    /// <summary>Minimum seconds between automatic connect attempts.</summary>
    public int CooldownSeconds { get; set; } = 20;

    /// <summary>Only auto-switch when the AirPods were seen nearby over Bluetooth LE recently.</summary>
    public bool RequireNearby { get; set; } = false;

    /// <summary>Pause this PC's audio when the AirPods switch to another device (instead of playing on speakers).</summary>
    public bool PauseWhenTakenAway { get; set; } = true;
    /// <summary>The output Windows fell back to when the AirPods left: counts as the PC's speakers,
    /// even if it's a headset dongle (it stays "present" with the headset switched off).</summary>
    public string FallbackOutput { get; set; } = "";
    /// <summary>Headset name -> its hands-free (mic) driver, remembered while it was connected:
    /// Windows doesn't list it while it's disconnected, which is when connecting needs it.</summary>
    public Dictionary<string, string> HandsFreeFilters { get; set; } = new();

    /// <summary>Make the AirPods the default output after connecting.</summary>
    public bool MakeDefault { get; set; } = true;

    /// <summary>Pause when you take an AirPod out, resume when you put it back.</summary>
    public bool EarDetection { get; set; } = false;   // 1.2–1.3 setting, unused; kept so old settings files load
    /// <summary>Pause when an AirPod comes out, resume when it goes back (2.1.2+). Reacts a few seconds late:
    /// Windows only sees the AirPods' public status broadcasts, which arrive every few seconds.</summary>
    public bool PauseOnEarOut { get; set; } = true;   // 2.2–2.3 ear detection, removed in 2.3.1; kept so settings files load
    /// <summary>Hand the AirPods to the Mac/iPhone during iPhone calls, then take them back and resume.</summary>
    public bool CallHandoff { get; set; } = true;
    /// <summary>Where the AirPods must stay: "off" (automatic), "pc" or "mac". Shared with the Mac app.</summary>
    public string LockTo { get; set; } = "off";
    /// <summary>When LockTo last changed (Unix ms); the newest change wins between PC and Mac.</summary>
    public long LockTime { get; set; }
    /// <summary>How the Mac link connects: "wifi" or "bluetooth". Shared with the Mac; the newest change wins.</summary>
    /// <summary>"auto" (Bluetooth, else Wi-Fi), "wifi" or "bluetooth". Shared with the Mac.</summary>
    public string LinkVia { get; set; } = "auto";
    /// <summary>Apps whose sound never takes the AirPods to this PC (process names, lowercase).</summary>
    public List<string> IgnoredApps { get; set; } = new();
    /// <summary>Last time the Mac link was up (UTC), to say "offline since".</summary>
    public DateTime MacLastSeen { get; set; }
    /// <summary>Notice when an AirPod gets low (10%).</summary>
    public bool LowBatteryAlert { get; set; } = true;
    /// <summary>Download and install new versions by itself (signed releases only).</summary>
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Version that last ran, to say "updated to X" once.</summary>
    public string LastVersion { get; set; } = "";
    /// <summary>Small notices when the AirPods switch (or can't).</summary>
    public bool SwitchNotices { get; set; } = true;
    public long LinkViaTime { get; set; }
    /// <summary>Unlinked here while the Mac was out of reach: tell it next time it's found, so it forgets this PC too.</summary>
    public string UnpairMacId { get; set; } = "";
    public string UnpairKey { get; set; } = "";
    /// <summary>This PC's random id for the Mac link (made on first run).</summary>
    public string PcId { get; set; } = "";
    /// <summary>The linked Mac: its id, name, and the pairing key protected with Windows DPAPI.</summary>
    public string MacId { get; set; } = "";
    public string MacName { get; set; } = "";
    public string MacKey { get; set; } = "";
    /// <summary>First-run setup finished (or skipped).</summary>
    public bool SetupDone { get; set; }
    /// <summary>
    /// Your Start with Windows choice (null = never chosen here). Uninstalling removes the startup
    /// entry; a reinstall that keeps the settings puts it back from this.
    /// </summary>
    public bool? StartAtSignIn { get; set; }
    /// <summary>Optional fixed address of the Mac (e.g. "192.168.1.20"); empty = find it automatically.</summary>
    public string MacHost { get; set; } = "";

    /// <summary>Speakers muted for a switch and not yet unmuted (endpoint id). If SoundBaton was closed
    /// in those few seconds (crash, sign-out), the next start unmutes them.</summary>
    public string PendingUnmute { get; set; } = "";

    /// <summary>Show the battery card when the case is opened nearby.</summary>
    public bool BatteryPopup { get; set; } = true;

    /// <summary>Disconnect after this many minutes of silence so other devices can take over (0 = never).</summary>
    public int IdleDisconnectMinutes { get; set; } = 0;

    /// <summary>Ignore Bluetooth LE signals weaker than this (other people's AirPods far away).</summary>
    public short MinSignalDbm { get; set; } = -90;

    /// <summary>Ctrl+Alt+A connects / disconnects.</summary>
    public bool Hotkey { get; set; } = true;

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SoundBaton");
    public static string FilePath => Path.Combine(Folder, "settings.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Settings Load()
    {
        Settings? s = null;
        try
        {
            if (File.Exists(FilePath))
                s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json);
        }
        catch (Exception ex)
        {
            // Keep the unreadable file for a bug report instead of overwriting it with defaults.
            Log.Write($"settings load failed: {ex.Message}");
            try { File.Copy(FilePath, FilePath + ".bad", true); } catch { }
        }
        s ??= new Settings();
        if (string.IsNullOrEmpty(s.PcId)) s.PcId = LinkCrypto.NewId();
        s.Save();
        return s;
    }

    private static readonly object SaveLock = new();

    public void Save()
    {
        lock (SaveLock)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                // Write a temp file, then swap it in: a crash or power cut mid-save can't leave a
                // half-written settings.json (which would lose the Mac link and setup).
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
                File.Move(tmp, FilePath, true);
            }
            catch (Exception ex) { Log.Write($"settings save failed: {ex.Message}"); }
        }
    }

    // ---- Start with Windows (per-user Run key, no admin needed) ----
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    // Newer Windows 11 builds only run a Run-key entry that also has an "enabled" entry here (the
    // same flag Task Manager's Startup apps flips). First byte: even = enabled, odd = turned off.
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private static bool? Approved()
    {
        using var k = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        return k?.GetValue("SoundBaton") is byte[] b && b.Length > 0 ? (b[0] & 1) == 0 : null;
    }

    /// <summary>True when SoundBaton will start at sign-in (registered and not turned off in Task Manager).</summary>
    public static bool StartWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("SoundBaton") is string && Approved() != false;
        }
        set => SetStartWithWindows(value, userChoice: false);
    }

    /// <summary>
    /// Registers (or removes) the sign-in start. Marks it enabled only if Windows has no choice
    /// recorded yet, or when the user turned it on here themselves (userChoice), so a "Disabled" set
    /// in Task Manager isn't undone by an update.
    /// </summary>
    public static void SetStartWithWindows(bool value, bool userChoice)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            var exe = File.Exists(Installer.ExePath) ? Installer.ExePath : Environment.ProcessPath;
            if (value)
            {
                key.SetValue("SoundBaton", $"\"{exe}\" --tray");
                if (userChoice || Approved() == null)
                {
                    using var ak = Registry.CurrentUser.CreateSubKey(ApprovedKey);
                    ak.SetValue("SoundBaton", new byte[12] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
                }
            }
            else
            {
                key.DeleteValue("SoundBaton", false);
                using var ak = Registry.CurrentUser.OpenSubKey(ApprovedKey, true);
                ak?.DeleteValue("SoundBaton", false);
            }
            Log.Write($"start with Windows: {(value ? "on" : "off")}{(userChoice ? " (you chose)" : "")}");
        }
        catch (Exception ex) { Log.Write($"start with Windows: {ex.Message}"); }
    }
}

internal static class Log
{
    private static readonly object Lock = new();
    public static string FilePath => Path.Combine(Settings.Folder, "log.txt");

    /// <summary>The exe's file version, which carries the build number (e.g. 2.7.0.34).</summary>
    public static string FileVersion
    {
        get
        {
            try { if (Environment.ProcessPath is { } p && System.Diagnostics.FileVersionInfo.GetVersionInfo(p).FileVersion is { Length: > 0 } v) return v; }
            catch { }
            return typeof(Log).Assembly.GetName().Version?.ToString() ?? "?";
        }
    }

    public static void Write(string message)
    {
        try
        {
            lock (Lock)
            {
                Directory.CreateDirectory(Settings.Folder);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 512 * 1024) { File.Move(FilePath, FilePath + ".old", true); fi.Refresh(); }
                // A new log starts with a UTF-8 byte order mark: without it Notepad and other tools read
                // the file as ANSI and show "’" or "…" as garbage.
                if (!fi.Exists || fi.Length == 0) File.WriteAllBytes(FilePath, [0xEF, 0xBB, 0xBF]);
                File.AppendAllText(FilePath, string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {message}{Environment.NewLine}"));
            }
        }
        catch { /* logging must never crash the app */ }
    }
}
