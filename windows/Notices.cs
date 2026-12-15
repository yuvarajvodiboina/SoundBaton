using System.Diagnostics;
using Microsoft.Win32;

namespace SoundBaton;

/// <summary>Whether Windows lets apps show notifications at all.</summary>
internal static class Notices
{
    /// <summary>False when "Notifications" is switched off for every app in Windows Settings.</summary>
    public static bool WindowsAllows()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings");
            return k?.GetValue("NOC_GLOBAL_SETTING_TOASTS_ENABLED") is not int v || v != 0;
        }
        catch { return true; }
    }

    public static void OpenSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:notifications") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write($"open notification settings: {ex.Message}"); }
    }
}
