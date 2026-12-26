namespace SoundBaton;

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
