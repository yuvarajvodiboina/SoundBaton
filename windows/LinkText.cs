using System.Globalization;
using System.Text;

namespace SoundBaton;

/// <summary>Text handling for the Mac link: nothing the other side sends can overflow or garble the PC.</summary>
internal static class LinkText
{
    /// <summary>
    /// ReadLine with a 16 KB cap: nothing the other side sends (or something pretending to be the
    /// Mac) can make this PC buffer an endless line. Returns null at the end of the stream.
    /// </summary>
    public static string? ReadLineMax(TextReader r, int max = 16384)
    {
        var sb = new StringBuilder();
        while (true)
        {
            int c = r.Read();
            if (c < 0) return sb.Length == 0 ? null : sb.ToString();
            if (c == '\n') return sb.ToString().TrimEnd('\r');
            if (sb.Length >= max) throw new IOException("line too long from the Mac");
            sb.Append((char)c);
        }
    }

    /// <summary>A Mac name received over the network, made safe to show: no control characters, 40 chars max.</summary>
    public static string CleanName(string? n)
    {
        var t = new string((n ?? "").Where(ch => !char.IsControl(ch)).ToArray()).Trim();
        return t.Length == 0 ? "Mac" : t.Length > 40 ? t[..40] : t;
    }

    /// <summary>A battery percent from the Mac: 0-100, anything else is -1 (unknown).</summary>
    public static int Percent(string s) =>
        int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) && v is >= 0 and <= 100 ? v : -1;

    /// <summary>A sequence number or time from the link: plain ASCII digits only, whatever the PC's
    /// regional settings.</summary>
    public static bool TryNumber(string s, out long v) =>
        long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v);

    /// <summary>
    /// An AirPods name as people know it. Windows can list them as "Name - Find My"; only the shown
    /// name drops that, matching and settings keep the real one.
    /// </summary>
    /// <summary>True when an audio device name is this headset or its hands-free (mic) half, e.g.
    /// "Sam's AirPods - Find My Hands-Free" for "Sam's AirPods - Find My". Not another headset
    /// whose name only starts the same ("AirPods Pro" isn't part of "AirPods").</summary>
    /// Windows sometimes hands out the hands-free name unexpanded, as
    /// "@System32\drivers\bthhfenum.sys,#2;%1 Hands-Free%0\r\n;(Sam's AirPods - Find My)".
    public static bool SameHeadset(string name, string headset) =>
        name.Equals(headset, StringComparison.OrdinalIgnoreCase)
        || name.Equals(headset + " Hands-Free", StringComparison.OrdinalIgnoreCase)
        || (name.StartsWith('@') && name.TrimEnd().EndsWith(";(" + headset + ")", StringComparison.OrdinalIgnoreCase));

    /// <summary>An app's process name as people know it: "chrome" -> "Google Chrome".</summary>
    public static string AppName(string? process)
    {
        if (string.IsNullOrWhiteSpace(process)) return "";
        var p = process.Trim();
        if (p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) p = p[..^4];
        return p.ToLowerInvariant() switch
        {
            "chrome" => "Google Chrome", "msedge" => "Microsoft Edge", "firefox" => "Firefox", "brave" => "Brave",
            "opera" => "Opera", "spotify" => "Spotify", "vlc" => "VLC", "discord" => "Discord", "teams" or "ms-teams" => "Microsoft Teams",
            "zoom" => "Zoom", "wmplayer" => "Windows Media Player", "applemusic" => "Apple Music", "netflix" => "Netflix",
            _ => char.ToUpperInvariant(p[0]) + p[1..],
        };
    }

    /// <summary>"Linked to Sam's MacBook over Wi-Fi" -> "Linked over Wi-Fi", for a card that already shows the Mac's name.</summary>
    public static string WithoutName(string status, string name) =>
        name.Length == 0 ? status : status.Replace($" to {name}", "").Replace($" {name}", " your Mac");

    public static string ShowName(string? n)
    {
        var t = (n ?? "").Trim();
        foreach (var dash in new[] { " - Find My", " – Find My", " — Find My" })
            if (t.EndsWith(dash, StringComparison.OrdinalIgnoreCase)) return t[..^dash.Length].TrimEnd();
        return t;
    }

    /// <summary>A TCP port from the network or the settings: 1-65535, or false.</summary>
    public static bool TryPort(string s, out int port)
    {
        port = TryNumber(s, out var v) && v is >= 1 and <= 65535 ? (int)v : 0;
        return port != 0;
    }
}
