using WuFallback.Core;

var flags = new HashSet<string>(args.Select(a => a.ToLowerInvariant()));

const string usage = """
    WuFallback.Cli – springt ein, wenn Windows Update scheitert

      --auto           Nur aktiv, wenn Windows Update zuletzt einen Fehler protokolliert hat
                       (so startet die geplante Aufgabe die Anwendung)
      --force          Sofort suchen und installieren, auch ohne Windows-Update-Fehler
      --scan           Nur ausstehende Updates auflisten
      --defender       Defender-Signaturen direkt aktualisieren (MpCmdRun / mpam-fe.exe)
      --reset          Windows-Update-Komponenten zurücksetzen
      --status         Aktuelle Windows-Update-Fehler und Zustand der Aufgabe anzeigen
      --install-task   Geplante Aufgabe einrichten (Auslöser: Fehler im Windows-Update-Protokoll)
      --remove-task    Geplante Aufgabe entfernen
      --drivers        Mit --auto/--force/--scan: auch Treiber berücksichtigen
    """;

if (flags.Count == 0 || flags.Contains("--help") || flags.Contains("-h") || flags.Contains("/?"))
{
    Console.WriteLine(usage);
    return 0;
}

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
Log.Line += Console.WriteLine;

try
{
    bool drivers = flags.Contains("--drivers");

    if (flags.Contains("--install-task"))
    {
        var (ok, msg) = FallbackTask.Install(Environment.ProcessPath ?? FallbackTask.CliPath);
        Log.Write(ok ? "Geplante Aufgabe eingerichtet." : $"Einrichten fehlgeschlagen: {msg}");
        return ok ? 0 : 1;
    }

    if (flags.Contains("--remove-task"))
    {
        var (ok, msg) = FallbackTask.Remove();
        Log.Write(ok ? "Geplante Aufgabe entfernt." : $"Entfernen fehlgeschlagen: {msg}");
        return ok ? 0 : 1;
    }

    if (flags.Contains("--reset"))
    {
        return await Repair.ResetComponentsAsync(cts.Token) ? 0 : 1;
    }

    if (flags.Contains("--status"))
    {
        Log.Write($"Geplante Aufgabe „{FallbackTask.TaskName}“: {(FallbackTask.Exists() ? "eingerichtet" : "nicht eingerichtet")}");
        var errors = WuErrorProbe.Recent(TimeSpan.FromHours(48));
        Log.Write($"Windows-Update-Fehler in den letzten 48 Stunden: {errors.Count}");
        foreach (var e in errors.Take(5))
            Log.Write($"  {e.TimeUtc.ToLocalTime():yyyy-MM-dd HH:mm}  [{e.Id}] {e.Summary}");
        return 0;
    }

    if (flags.Contains("--scan"))
    {
        var items = await new UpdateEngine().SearchAsync(drivers, cts.Token);
        Log.Write($"{items.Count} Update(s) ausstehend.");
        foreach (var u in items)
            Log.Write($"  {u.Kb,-10} {u.SizeText,9}  {u.Title}{(u.IsUpgrade ? "  [Feature-Upgrade]" : "")}");
        return 0;
    }

    if (flags.Contains("--defender"))
    {
        var (ok, detail) = await DefenderFallback.RunAsync(m => Log.Write(m), cts.Token);
        Log.Write(ok ? $"✔ {detail}" : $"✖ {detail}");
        return ok ? 0 : 1;
    }

    if (flags.Contains("--auto") || flags.Contains("--force"))
    {
        return await AutoRunner.RunAsync(force: flags.Contains("--force"), includeDrivers: drivers, ct: cts.Token);
    }

    Console.WriteLine(usage);
    return 2;
}
catch (OperationCanceledException)
{
    Log.Write("Abgebrochen.");
    return 130;
}
catch (Exception ex)
{
    Log.Write($"Unerwarteter Fehler: {ex}");
    return 1;
}
