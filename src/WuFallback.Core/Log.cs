namespace WuFallback.Core;

/// <summary>Minimales Protokoll: Datei unter %ProgramData%\WuFallback plus Ereignis für GUI/CLI.</summary>
public static class Log
{
    static readonly object Gate = new();

    public static event Action<string>? Line;

    public static string Dir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "WuFallback");

    public static string FilePath => Path.Combine(Dir, "log.txt");

    public static void Write(string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}";
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Dir);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 1_000_000)
                {
                    var old = Path.Combine(Dir, "log.old.txt");
                    File.Move(FilePath, old, overwrite: true);
                }
                File.AppendAllText(FilePath, line + Environment.NewLine);
            }
        }
        catch
        {
            // Protokollieren darf nie die eigentliche Arbeit stören.
        }

        try { Line?.Invoke(line); } catch { }
    }
}
