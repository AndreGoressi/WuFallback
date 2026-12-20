namespace WuFallback.Core;

/// <summary>
/// Der „Einspringen“-Ablauf: nur aktiv, wenn Windows Update zuletzt einen Fehler protokolliert hat
/// (oder mit force). Sucht Updates und installiert sie über die Rückfall-Stufen der UpdateEngine.
/// </summary>
public static class AutoRunner
{
    public static async Task<int> RunAsync(
        bool force, bool includeDrivers, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var state = RunState.Load();
        var errors = WuErrorProbe.Recent(TimeSpan.FromHours(24));
        DateTime? newest = errors.Count > 0 ? errors.Max(e => e.TimeUtc) : null;

        if (!force)
        {
            if (newest is null)
            {
                Log.Write("Keine Windows-Update-Fehler in den letzten 24 Stunden – nichts zu tun.");
                return 0;
            }
            if (state.LastHandledErrorUtc is { } handled && newest <= handled)
            {
                Log.Write("Der neueste Windows-Update-Fehler wurde bereits behandelt – nichts zu tun.");
                return 0;
            }
            if (state.LastRunUtc is { } last && DateTime.UtcNow - last < TimeSpan.FromMinutes(15))
            {
                Log.Write("Letzter Lauf vor weniger als 15 Minuten – übersprungen.");
                return 0;
            }
            Log.Write($"Windows Update meldet einen Fehler ({errors[0].Summary}) – WuFallback springt ein.");
        }
        else
        {
            Log.Write("Manueller Lauf (force).");
        }

        state.LastRunUtc = DateTime.UtcNow;
        state.Save();

        int exit = 0;
        try
        {
            var engine = new UpdateEngine();
            var found = await engine.SearchAsync(includeDrivers, ct).ConfigureAwait(false);

            foreach (var up in found.Where(u => u.IsUpgrade))
                Log.Write($"Übersprungen (Feature-Upgrade, wird nie automatisch installiert): {up.Title}");

            var todo = found.Where(u => !u.IsUpgrade).ToList();
            Log.Write($"{todo.Count} Update(s) ausstehend.");

            if (todo.Count > 0)
            {
                var outcomes = await engine.InstallAsync(todo, progress, ct).ConfigureAwait(false);
                int ok = outcomes.Count(o => o.Success);
                Log.Write($"Ergebnis: {ok}/{outcomes.Count} erfolgreich.");
                if (outcomes.Any(o => o.RebootRequired)) Log.Write("Ein Neustart ist erforderlich.");
                exit = ok == outcomes.Count ? 0 : 1;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Wenn schon die Suche scheitert, wenigstens die Defender-Signaturen direkt aktualisieren.
            Log.Write($"Suche fehlgeschlagen: {ex.Message}");
            var d = await DefenderFallback.RunAsync(m => Log.Write(m), ct).ConfigureAwait(false);
            Log.Write(d.Ok ? $"✔ {d.Detail}" : $"✖ Defender-Rückfall: {d.Detail}");
            exit = d.Ok ? 0 : 1;
        }
        finally
        {
            MarkHandled(state, newest);
        }

        return exit;
    }

    /// <summary>
    /// Fehler, die unsere eigenen Versuche im Windows-Update-Protokoll erzeugt haben, gelten ebenfalls
    /// als behandelt – sonst würde die geplante Aufgabe sich selbst immer wieder auslösen.
    /// </summary>
    static void MarkHandled(RunState state, DateTime? before)
    {
        var after = WuErrorProbe.Recent(TimeSpan.FromHours(24));
        DateTime? latest = after.Count > 0 ? after.Max(e => e.TimeUtc) : before;
        if (latest is not null) state.LastHandledErrorUtc = latest;
        state.LastRunUtc = DateTime.UtcNow;
        state.Save();
    }
}
