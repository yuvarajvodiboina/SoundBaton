using System.Text;
using System.Windows.Forms;

namespace SoundBaton;

internal static class Program
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int RegisterApplicationRestart(string? commandLine, int flags);

    [STAThread]
    private static int Main(string[] args)
    {
        // Command-line test modes. Each writes a report to %APPDATA%\SoundBaton\diag.txt and exits:
        //   SoundBaton.exe --diag            list Bluetooth audio devices + default output + sound level
        //   SoundBaton.exe --ble 15          listen 15 s for AirPods Bluetooth LE status and print it
        //   SoundBaton.exe --connect         connect the configured AirPods to this PC
        //   SoundBaton.exe --disconnect      disconnect them
        // First line, before anything can fail: proves Windows launched us (e.g. at sign-in).
        Log.Write($"launch: {Environment.ProcessPath} {string.Join(' ', args)}");
        bool startHidden = args.Length > 0 && args[0].Equals("--tray", StringComparison.OrdinalIgnoreCase);
        // The setup wizard and its uninstaller close a running copy this way.
        if (args.Length > 0 && args[0].Equals("--quit", StringComparison.OrdinalIgnoreCase)) { Installer.QuitRunningCopy(); return 0; }
        if (args.Length > 0 && args[0].Equals("--uninstall", StringComparison.OrdinalIgnoreCase))
            return Installer.UninstallFromCommandLine(args.Contains("--quiet"));
        if (args.Length > 0 && !startHidden) return RunCli(args);

        // Always run from the per-user install (installs/updates it on first run of a new version).
        if (Installer.HandOff(args)) return 0;

        using var single = new Mutex(true, Installer.MutexName, out bool first);
        if (!first)
        {
            // Already running: bring its window up instead.
            if (EventWaitHandle.TryOpenExisting(Installer.ShowEventName, out var show)) { using (show) show.Set(); }
            return 0;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.ThreadException += (_, e) => Log.Write($"UI error: {e.Exception}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"fatal: {e.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write($"background error: {e.Exception.GetBaseException().Message}"); e.SetObserved(); };
        Microsoft.Win32.SystemEvents.SessionEnding += (_, e) => Log.Write($"Windows asked apps to close ({e.Reason})");

        // If Windows closes us without really shutting down (an installer or app update using
        // Restart Manager does this), ask it to start us again afterwards, in the tray.
        try
        {
            int hr = RegisterApplicationRestart("--tray", 0);
            if (hr != 0) Log.Write($"restart registration failed (0x{hr:X8})");
        }
        catch (Exception ex) { Log.Write($"restart registration: {ex.Message}"); }

        Installer.RegisterInApps();
        Fluent.Load();
        var wpf = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        wpf.DispatcherUnhandledException += (_, e) => { Log.Write($"window error: {e.Exception}"); e.Handled = true; };
        try { Application.Run(new TrayApp(Settings.Load(), startHidden)); }
        catch (Exception ex) { Log.Write($"fatal: {ex}"); throw; }
        Log.Write("SoundBaton exited");
        return 0;
    }

    private static int RunCli(string[] args)
    {
        var settings = Settings.Load();
        var sb = new StringBuilder();
        void Out(string s) { lock (sb) sb.AppendLine(s); Console.WriteLine(s); }
        int code = 0;

        try
        {
            switch (args[0].ToLowerInvariant())
            {
                case "--diag":
                    Diagnostics.Run(settings, 0, Out);
                    break;

                case "--ble":
                    Diagnostics.Run(settings, args.Length > 1 && int.TryParse(args[1], out var secs) ? secs : 15, Out);
                    break;

                case "--connect":
                    bool ok = BluetoothAudio.ConnectAndWait(settings.DeviceName, TimeSpan.FromSeconds(12), settings.MakeDefault);
                    Out(ok ? "Connected." : "Connect FAILED (see log.txt).");
                    code = ok ? 0 : 1;
                    break;

                case "--disconnect":
                    Out(BluetoothAudio.Disconnect(settings.DeviceName) ? "Disconnect request sent." : "Disconnect FAILED.");
                    break;

                default:
                    Out("Usage: SoundBaton.exe [--diag | --ble <seconds> | --connect | --disconnect]");
                    code = 2;
                    break;
            }
        }
        catch (Exception ex) { Out($"ERROR: {ex}"); code = 1; }

        try
        {
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(Path.Combine(Settings.Folder, "diag.txt"), sb.ToString());
        }
        catch { }
        return code;
    }
}
