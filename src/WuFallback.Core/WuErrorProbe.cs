using System.Diagnostics.Eventing.Reader;

namespace WuFallback.Core;

public sealed record WuError(DateTime TimeUtc, int Id, string Summary);

/// <summary>Liest Fehler (Level 2) aus dem Windows-Update-Clientprotokoll.</summary>
public static class WuErrorProbe
{
    public const string LogName = "Microsoft-Windows-WindowsUpdateClient/Operational";

    /// <summary>Fehlerereignisse im angegebenen Zeitfenster, neueste zuerst.</summary>
    public static List<WuError> Recent(TimeSpan window)
    {
        var result = new List<WuError>();
        try
        {
            long ms = (long)window.TotalMilliseconds;
            var query = new EventLogQuery(LogName, PathType.LogName,
                $"*[System[(Level=2) and TimeCreated[timediff(@SystemTime) <= {ms}]]]")
            {
                ReverseDirection = true
            };

            using var reader = new EventLogReader(query);
            EventRecord? rec;
            while ((rec = reader.ReadEvent()) != null)
            {
                using (rec)
                {
                    string text = "";
                    try { text = rec.FormatDescription() ?? ""; } catch { }
                    var first = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                                    .FirstOrDefault() ?? $"Ereignis {rec.Id}";
                    var time = rec.TimeCreated?.ToUniversalTime() ?? DateTime.MinValue;
                    result.Add(new WuError(time, rec.Id, first));
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Windows-Update-Protokoll nicht lesbar: {ex.Message}");
        }
        return result;
    }
}
