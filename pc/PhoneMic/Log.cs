namespace PhoneMic;

internal static class Log
{
    private static readonly object Gate = new();

    static Log()
    {
        try
        {
            Directory.CreateDirectory(AppInfo.DataDir);
            var fi = new FileInfo(AppInfo.LogPath);
            if (fi.Exists && fi.Length > 300_000)
                fi.Delete();
        }
        catch { }
    }

    public static void Info(string msg) => Write("INFO ", msg);
    public static void Warn(string msg) => Write("WARN ", msg);
    public static void Error(string msg) => Write("ERROR", msg);

    private static void Write(string level, string msg)
    {
        try
        {
            lock (Gate)
                File.AppendAllText(AppInfo.LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {msg}{Environment.NewLine}");
        }
        catch { }
    }
}
