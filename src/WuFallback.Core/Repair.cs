namespace WuFallback.Core;

/// <summary>Setzt die Windows-Update-Komponenten zurück (SoftwareDistribution und catroot2 werden umbenannt).</summary>
public static class Repair
{
    static readonly string[] StopOrder = { "wuauserv", "bits", "cryptsvc", "msiserver" };
    static readonly string[] StartOrder = { "cryptsvc", "bits", "wuauserv" };

    public static Task<bool> ResetComponentsAsync(CancellationToken ct = default) =>
        Task.Run(() =>
        {
            Log.Write("Setze Windows-Update-Komponenten zurück …");

            foreach (var svc in StopOrder)
            {
                Proc.Run("net.exe", $"stop {svc} /y", out _, 60_000);
            }

            var windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var stamp = DateTime.Now.ToString("yyyyMMddHHmmss");
            bool ok = Rename(Path.Combine(windir, "SoftwareDistribution"), stamp)
                    & Rename(Path.Combine(windir, "System32", "catroot2"), stamp);

            foreach (var svc in StartOrder)
            {
                Proc.Run("net.exe", $"start {svc}", out _, 60_000);
            }

            Log.Write(ok
                ? "Komponenten zurückgesetzt (alte Ordner mit Endung .bak_… behalten)."
                : "Zurücksetzen nur teilweise gelungen – Details siehe oben.");
            return ok;
        }, ct);

    static bool Rename(string path, string stamp)
    {
        try
        {
            if (!Directory.Exists(path)) return true;
            Directory.Move(path, $"{path}.bak_{stamp}");
            Log.Write($"  {path} → .bak_{stamp}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"  {path}: {ex.Message}");
            return false;
        }
    }
}
