using System.Text.Json;

namespace WuFallback.Core;

/// <summary>Merkt sich, welcher Windows-Update-Fehler schon behandelt wurde (verhindert Endlosschleifen).</summary>
public sealed class RunState
{
    public DateTime? LastHandledErrorUtc { get; set; }
    public DateTime? LastRunUtc { get; set; }

    static string StatePath => Path.Combine(Log.Dir, "state.json");

    public static RunState Load()
    {
        try
        {
            return JsonSerializer.Deserialize<RunState>(File.ReadAllText(StatePath)) ?? new RunState();
        }
        catch
        {
            return new RunState();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Log.Dir);
            File.WriteAllText(StatePath, JsonSerializer.Serialize(this));
        }
        catch { }
    }
}
