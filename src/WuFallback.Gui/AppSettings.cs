using System.Text.Json;

namespace WuFallback.Gui;

/// <summary>Einstellungen der Oberfläche (pro Benutzer unter %LocalAppData%\WuFallback\settings.json).</summary>
internal sealed class AppSettings
{
    /// <summary>Schließen minimiert in den Infobereich (Tray), statt das Programm zu beenden.</summary>
    public bool MinimizeToTray { get; set; }

    static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WuFallback", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch { }
    }
}
