# WuFallback

Minimaler Ersatz-Updater für Windows 10/11, der **nur dann einspringt, wenn das echte Windows Update scheitert** –
egal mit welchem Fehlercode (z. B. `0x80004002` beim Defender-Update KB2267602).

WinUI 3 · .NET 8 · portabel (self-contained, kein Installer) · MIT-Lizenz · Build per GitHub Actions.

## Funktionsweise

```
Windows Update schreibt einen Fehler (Level 2) ins Ereignisprotokoll
   Microsoft-Windows-WindowsUpdateClient/Operational
        │
        ▼  geplante Aufgabe „WuFallback“ (Ereignis-Auslöser, SYSTEM, 2 min Verzögerung)
WuFallback.Cli.exe --auto
        │   neuer, noch nicht behandelter Fehler?  nein → beenden
        ▼
Suche (direkt bei Microsoft, WSUS-Richtlinie wird umgangen)
        │   Feature-Upgrades werden nie automatisch installiert
        ▼
je Update:  1. Windows Update Agent API (Download + Installation)
            2. nur Defender-Signaturen: MpCmdRun -SignatureUpdate → mpam-fe.exe
               (Authenticode-Signatur wird geprüft, bevor die Datei startet)
            3. Dateien selbst per HTTP laden → IUpdate.CopyToCache → installieren
            4. sonst: Link zum Microsoft Update Catalog im Protokoll
```

Es läuft **kein Hintergrunddienst**: Die Aufgabe startet das Programm nur bei einem Fehler. Fehler, die durch die
eigenen Versuche entstehen, werden als „behandelt“ markiert, damit sich die Aufgabe nicht selbst auslöst
(`%ProgramData%\WuFallback\state.json`). Protokoll: `%ProgramData%\WuFallback\log.txt`.

## Benutzung

**GUI (`WuFallback.exe`, braucht Administratorrechte):** suchen, Auswahl installieren, Defender-Signaturen direkt
aktualisieren, Komponenten zurücksetzen, und der Schalter *Automatischer Fallback* richtet die geplante Aufgabe ein/aus.

**CLI (`WuFallback.Cli.exe`):**

| Parameter | Wirkung |
|---|---|
| `--auto` | nur aktiv, wenn Windows Update zuletzt einen Fehler protokolliert hat |
| `--force` | sofort suchen + installieren |
| `--scan` | ausstehende Updates auflisten |
| `--defender` | Defender-Signaturen direkt aktualisieren |
| `--reset` | Update-Komponenten zurücksetzen (`SoftwareDistribution`, `catroot2` werden umbenannt) |
| `--status` | letzte Windows-Update-Fehler + Zustand der Aufgabe |
| `--install-task` / `--remove-task` | geplante Aufgabe einrichten / entfernen |
| `--drivers` | zusätzlich Treiber berücksichtigen |

## Bauen

GitHub Actions (`.github/workflows/build.yml`) baut bei jedem Push `x64` und `ARM64` und lädt die ZIPs als Artefakt
hoch; bei einem Tag `v*` entsteht zusätzlich ein Release. Lokal:

```powershell
dotnet publish src/WuFallback.Gui/WuFallback.Gui.csproj -c Release -r win-x64 -p:Platform=x64 --self-contained -o out/x64
dotnet publish src/WuFallback.Cli/WuFallback.Cli.csproj -c Release -r win-x64 --self-contained -o out/x64
```

GUI und CLI müssen im selben Ordner liegen. Die Windows-App-SDK-Version ist als `1.6.*` gleitend eingetragen
(`WuFallback.Gui.csproj`); für reproduzierbare Builds fest pinnen oder auf eine neuere Linie anheben.

## Grenzen

- Die Windows Update Agent API ist dieselbe, die auch Windows Update benutzt. Ist ihr Kern beschädigt, hilft oft erst `--reset`
  (danach `sfc /scannow` und `DISM /Online /Cleanup-Image /RestoreHealth`).
- Ist der Dienst *Windows Update* per Starttyp **deaktiviert** (0x80070422), schaltet WuFallback ihn nicht von selbst ein.
- Stufe 3 (`CopyToCache`) ist Best-Effort: Nicht für jedes Update sind die Download-URLs vorab abrufbar.
- Abbrechen wirkt erst nach dem aktuellen COM-Aufruf (die Windows-Update-API ist synchron).
- Der Code ist nicht von Microsoft; Updates kommen aber ausschließlich über Microsoft-Quellen (Windows Update, `go.microsoft.com`).
