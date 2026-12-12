using System.Diagnostics;

namespace SoundBaton;

/// <summary>
/// Per-user install, no admin needed: SoundBaton copies itself to %LOCALAPPDATA%\Programs\SoundBaton,
/// adds a Start menu shortcut, and always runs from there. Running a newer SoundBaton.exe from anywhere
/// (e.g. a fresh download) updates the installed copy and restarts it, so "Start with Windows" and the
/// shortcut never point at an old folder.
/// </summary>
internal static class Installer
{
    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "SoundBaton");
    public static string ExePath => Path.Combine(Dir, "SoundBaton.exe");
    private static string Shortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "SoundBaton.lnk");

    public const string MutexName = "SoundBaton.SingleInstance";
    public const string QuitEventName = "SoundBaton.Quit";
    public const string ShowEventName = "SoundBaton.Show";
    /// <summary>Uninstalling with "delete settings": unlink the Mac (so it stops listing this PC), then quit.</summary>
    public const string UnlinkQuitEventName = "SoundBaton.UnlinkQuit";

    public static bool IsInstalledCopy =>
        string.Equals(Path.GetFullPath(Environment.ProcessPath ?? ""), Path.GetFullPath(ExePath), StringComparison.OrdinalIgnoreCase);

    private static Version? FileVersion(string path)
    {
        try { return Version.TryParse(FileVersionInfo.GetVersionInfo(path).FileVersion, out var v) ? v : null; }
        catch { return null; }
    }

    /// <summary>
    /// Run first thing at startup. If this exe isn't the installed copy: install/update it and start
    /// the installed copy instead. Returns true if this process should exit.
    /// </summary>
    public static bool HandOff(string[] args)
    {
        if (IsInstalledCopy || Environment.ProcessPath == null) return false;
        try
        {
            var mine = typeof(Installer).Assembly.GetName().Version;
            var installed = File.Exists(ExePath) ? FileVersion(ExePath) : null;
            if (installed == null || (mine != null && mine > installed))
            {
                QuitRunningCopy();
                Directory.CreateDirectory(Dir);
                for (int i = 0; ; i++)
                {
                    try { File.Copy(Environment.ProcessPath, ExePath, true); break; }
                    catch (IOException) when (i < 20) { Thread.Sleep(500); }
                }
                CreateShortcut();
                Interop.Native.RefreshShellIcons();   // new version may have a new icon
                if (Settings.StartWithWindows) Settings.StartWithWindows = true;   // re-point at the installed copy
                Log.Write($"installed SoundBaton {mine} to {Dir}");
            }
            Process.Start(new ProcessStartInfo(ExePath, string.Join(' ', args)) { UseShellExecute = false, WorkingDirectory = Dir });
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"install failed ({ex.Message}); running from {Environment.ProcessPath}");
            return false;
        }
    }

    /// <summary>Asks a running SoundBaton to quit and waits until it has.</summary>
    public static void QuitRunningCopy(bool unlinkFirst = false)
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(unlinkFirst ? UnlinkQuitEventName : QuitEventName, out var quit)) { using (quit) quit.Set(); }
            using var m = new Mutex(false, MutexName);
            try { if (m.WaitOne(TimeSpan.FromSeconds(10))) m.ReleaseMutex(); }
            catch (AbandonedMutexException) { }
        }
        catch (Exception ex) { Log.Write($"quit running copy: {ex.Message}"); }
    }

    private static void CreateShortcut()
    {
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return;
            dynamic shell = Activator.CreateInstance(t)!;
            dynamic lnk = shell.CreateShortcut(Shortcut);
            lnk.TargetPath = ExePath;
            lnk.WorkingDirectory = Dir;
            lnk.Description = "SoundBaton: AirPods switching between this PC and your Mac";
            lnk.Save();
        }
        catch (Exception ex) { Log.Write($"shortcut: {ex.Message}"); }
    }

    /// <summary>
    /// "Save diagnostics": a zip on the Desktop with the log, the settings (link keys removed) and
    /// basic system info, to attach to a bug report. Returns the zip's path.
    /// </summary>
    public static string SaveDiagnostics()
    {
        var stamp = DateTime.Now.ToString("yyyy-MM-dd-HHmm", System.Globalization.CultureInfo.InvariantCulture);
        var zip = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"SoundBaton-diagnostics-{stamp}.zip");
        var tmp = Path.Combine(Path.GetTempPath(), $"SoundBaton-diag-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            void Copy(string src, string name) { try { if (File.Exists(src)) File.Copy(src, Path.Combine(tmp, name), true); } catch { } }
            Copy(Log.FilePath, "SoundBaton.log");
            Copy(Log.FilePath + ".old", "SoundBaton.old.log");
            try
            {
                var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Settings.FilePath))!.AsObject();
                foreach (var secret in new[] { "MacKey", "UnpairKey" }) if (json.ContainsKey(secret)) json[secret] = "(removed)";
                File.WriteAllText(Path.Combine(tmp, "settings.json"), json.ToJsonString(new() { WriteIndented = true }));
            }
            catch { }
            var v = typeof(Installer).Assembly.GetName().Version;
            File.WriteAllText(Path.Combine(tmp, "system.txt"),
                $"SoundBaton {v}\r\nWindows {Environment.OSVersion.Version}\r\n.NET {Environment.Version}\r\nInstalled copy: {IsInstalledCopy}\r\nStart with Windows: {Settings.StartWithWindows}\r\n");
            if (File.Exists(zip)) File.Delete(zip);
            System.IO.Compression.ZipFile.CreateFromDirectory(tmp, zip);
            Log.Write($"diagnostics saved to {zip}");
            return zip;
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SoundBaton";
    /// <summary>The entry the setup wizard (installer\windows\SoundBaton.iss, AppId SoundBaton) writes.</summary>
    private const string SetupKey = UninstallKey + "_is1";
    private static string SetupUninstaller => Path.Combine(Dir, "unins000.exe");

    /// <summary>True when SoundBaton was installed with the setup wizard, which then owns its Settings › Apps entry.</summary>
    public static bool FromSetup
    {
        get
        {
            try { using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(SetupKey); return k != null && File.Exists(SetupUninstaller); }
            catch { return false; }
        }
    }

    /// <summary>Lists SoundBaton in Settings › Apps (per user, no admin), with the current version.</summary>
    public static void RegisterInApps()
    {
        if (!IsInstalledCopy) return;
        if (FromSetup)
        {
            // One entry only: the setup's. Keep its version current after a self-update.
            try
            {
                Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
                using var s = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(SetupKey, true);
                var sv = typeof(Installer).Assembly.GetName().Version;
                if (s != null && sv != null) s.SetValue("DisplayVersion", $"{sv.Major}.{sv.Minor}.{sv.Build}");
                // Uninstall asks its questions here, on top (see Ask), then runs the setup's uninstaller.
                s?.SetValue("UninstallString", $"\"{ExePath}\" --uninstall");
            }
            catch (Exception ex) { Log.Write($"apps list entry: {ex.Message}"); }
            return;
        }
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(UninstallKey);
            var v = typeof(Installer).Assembly.GetName().Version;
            k.SetValue("DisplayName", "SoundBaton");
            k.SetValue("DisplayVersion", v == null ? "" : $"{v.Major}.{v.Minor}.{v.Build}");
            k.SetValue("Publisher", "CodeHorizon");
            k.SetValue("DisplayIcon", ExePath);
            k.SetValue("InstallLocation", Dir);
            k.SetValue("UninstallString", $"\"{ExePath}\" --uninstall");
            k.SetValue("QuietUninstallString", $"\"{ExePath}\" --uninstall --quiet");
            k.SetValue("NoModify", 1, Microsoft.Win32.RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, Microsoft.Win32.RegistryValueKind.DWord);
            try { k.SetValue("EstimatedSize", (int)(new FileInfo(ExePath).Length / 1024), Microsoft.Win32.RegistryValueKind.DWord); } catch { }
        }
        catch (Exception ex) { Log.Write($"apps list entry: {ex.Message}"); }
    }

    /// <summary>"SoundBaton.exe --uninstall" (from Settings › Apps): ask, close the running copy, remove everything.</summary>
    public static int UninstallFromCommandLine(bool quiet)
    {
        if (!quiet && Ask("Remove SoundBaton from this PC?\n\nYour AirPods stay paired with Windows. To stop your Mac listing this PC, unlink it in SoundBaton on the Mac.",
                System.Windows.Forms.MessageBoxButtons.OKCancel, System.Windows.Forms.MessageBoxDefaultButton.Button1)
            != System.Windows.Forms.DialogResult.OK) return 1;
        bool deleteData = Environment.GetCommandLineArgs().Contains("--delete-data", StringComparer.OrdinalIgnoreCase)
            || (!quiet && Ask("Also delete your SoundBaton settings and the link to your Mac?\n\nChoose No to keep them for the next time you install SoundBaton.",
                System.Windows.Forms.MessageBoxButtons.YesNo, System.Windows.Forms.MessageBoxDefaultButton.Button2) == System.Windows.Forms.DialogResult.Yes);
        QuitRunningCopy(unlinkFirst: deleteData);
        Uninstall(() => { }, deleteData);
        return 0;
    }

    /// <summary>
    /// A question that shows on top. Started from Settings › Apps, a plain message box (and the setup's
    /// own uninstaller) could open minimized, as a taskbar button only, so Uninstall seemed to do nothing.
    /// </summary>
    private static System.Windows.Forms.DialogResult Ask(string text, System.Windows.Forms.MessageBoxButtons buttons, System.Windows.Forms.MessageBoxDefaultButton def)
    {
        using var owner = new System.Windows.Forms.Form
        {
            TopMost = true, ShowInTaskbar = false, FormBorderStyle = System.Windows.Forms.FormBorderStyle.None,
            StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen, Size = new System.Drawing.Size(1, 1), Opacity = 0,
        };
        owner.Show();
        owner.Activate();
        return System.Windows.Forms.MessageBox.Show(owner, text, "Uninstall SoundBaton", buttons, System.Windows.Forms.MessageBoxIcon.Question, def);
    }

    /// <summary>Removes the startup entry, shortcut and installed files (and, if asked, the settings and Mac link), then quits.</summary>
    public static void Uninstall(Action quit, bool deleteData = false)
    {
        if (FromSetup)
        {
            // Installed with the setup wizard: its uninstaller removes everything it put there.
            // (It runs "SoundBaton.exe --quit" first, so this copy closes by itself.)
            try
            {
                Process.Start(new ProcessStartInfo(SetupUninstaller, deleteData ? "/SILENT /DELETEDATA" : "/SILENT") { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
                Log.Write("uninstalling with the setup's uninstaller");
                quit();
                return;
            }
            catch (Exception ex) { Log.Write($"setup uninstaller: {ex.Message}; removing it myself"); }
        }
        try
        {
            Settings.StartWithWindows = false;
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
            if (File.Exists(Shortcut)) File.Delete(Shortcut);
            // The running exe can't delete itself: a short-lived cmd does it once we've exited.
            var data = deleteData ? $" & rmdir /s /q \"{Settings.Folder}\"" : "";
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c timeout /t 3 /nobreak >nul & rmdir /s /q \"{Dir}\"{data}")
            { CreateNoWindow = true, UseShellExecute = false });
            Log.Write("uninstalled");
        }
        catch (Exception ex) { Log.Write($"uninstall: {ex.Message}"); }
        quit();
    }
}
