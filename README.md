# WuFallback

<img width="500" height="500" alt="WuFallback" src="https://github.com/user-attachments/assets/e9a99ecd-a88b-459f-9f52-127f972b1528" />

<img width="908" height="569" alt="Screenshot 2026-12-21 170014" src="https://github.com/user-attachments/assets/7d683bd1-338e-4e65-b20b-d1a80a820c35" />


A minimal replacement updater for Windows 10/11 that **only steps in when the real Windows Update fails**,
whatever the error code (e.g. `0x80004002` on the Defender update KB2267602).

WinUI 3 · .NET 8 · portable (self-contained, no installer) · MIT license · built with GitHub Actions.

## How it works

```
Windows Update writes an error (level 2) to the event log
   Microsoft-Windows-WindowsUpdateClient/Operational
        │
        ▼  scheduled task "WuFallback" (event trigger, SYSTEM, 2 min delay)
WuFallback.Cli.exe --auto
        │   new, not yet handled error?  no → exit
        ▼
Search (directly at Microsoft, bypasses any WSUS policy)
        │   Feature upgrades are never installed automatically
        ▼
per update:  1. Windows Update Agent API (download + install)
             2. Defender definitions only: MpCmdRun -SignatureUpdate → mpam-fe.exe
                (Authenticode signature is verified before the file is run)
             3. Download the files via HTTP → IUpdate.CopyToCache → install
             4. otherwise: log a link to the Microsoft Update Catalog
```

**No background service runs.** The task starts the program only when an error occurs. Errors caused by its own
attempts are marked as "handled" so the task cannot trigger itself
(`%ProgramData%\WuFallback\state.json`). Log: `%ProgramData%\WuFallback\log.txt`.

## Usage

**GUI (`WuFallback.exe`, requires administrator rights):** search, install a selection, update Defender definitions
directly, reset components. The *Automatic fallback* switch creates or removes the scheduled task.

**CLI (`WuFallback.Cli.exe`):**

| Parameter | Effect |
|---|---|
| `--auto` | acts only if Windows Update has recently logged an error |
| `--force` | search and install immediately |
| `--scan` | list pending updates |
| `--defender` | update Defender definitions directly |
| `--reset` | reset update components (`SoftwareDistribution` and `catroot2` are renamed) |
| `--status` | latest Windows Update errors + state of the task |
| `--install-task` / `--remove-task` | create / remove the scheduled task |
| `--drivers` | also consider drivers |

## Building

GitHub Actions (`.github/workflows/build.yml`) builds `x64` and `ARM64` on every push and uploads the ZIPs as
artifacts; a `v*` tag additionally creates a release. Locally:

```powershell
dotnet publish src/WuFallback.Gui/WuFallback.Gui.csproj -c Release -r win-x64 -p:Platform=x64 --self-contained -o out/x64
dotnet publish src/WuFallback.Cli/WuFallback.Cli.csproj -c Release -r win-x64 --self-contained -o out/x64
```

GUI and CLI must be in the same folder. The Windows App SDK version is a floating `1.6.*`
(`WuFallback.Gui.csproj`); pin it for reproducible builds or move to a newer line.

## Limitations

- The Windows Update Agent API is the same one Windows Update uses. If its core is damaged, `--reset` is often needed first
  (followed by `sfc /scannow` and `DISM /Online /Cleanup-Image /RestoreHealth`).
- If the *Windows Update* service start type is **disabled** (0x80070422), WuFallback does not re-enable it on its own.
- Stage 3 (`CopyToCache`) is best-effort: download URLs are not available up front for every update.
- Cancel only takes effect after the current COM call (the Windows Update API is synchronous).
- This code is not from Microsoft, but updates come exclusively from Microsoft sources (Windows Update, `go.microsoft.com`).
