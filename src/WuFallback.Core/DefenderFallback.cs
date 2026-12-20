using System.Runtime.InteropServices;

namespace WuFallback.Core;

/// <summary>
/// Aktualisiert die Defender-Signaturen (KB2267602) ohne Windows Update:
/// erst MpCmdRun.exe, dann das offizielle Offline-Paket mpam-fe.exe (Signatur wird geprüft).
/// </summary>
public static class DefenderFallback
{
    public static async Task<(bool Ok, string Detail)> RunAsync(Action<string> say, CancellationToken ct = default)
    {
        var notes = new List<string>();

        // 1) MpCmdRun -SignatureUpdate
        try
        {
            var mp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Windows Defender", "MpCmdRun.exe");
            if (File.Exists(mp))
            {
                say("  Defender: MpCmdRun -SignatureUpdate …");
                int rc = await Task.Run(() => Proc.Run(mp, "-SignatureUpdate", out _, 900_000), ct).ConfigureAwait(false);
                if (rc == 0) return (true, "Defender-Signaturen über MpCmdRun aktualisiert");
                notes.Add($"MpCmdRun Exit-Code {rc}");
            }
            else
            {
                notes.Add("MpCmdRun.exe nicht gefunden");
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            notes.Add("MpCmdRun: " + ex.Message);
        }

        // 2) Offline-Paket mpam-fe.exe von Microsoft
        string? dir = null;
        try
        {
            var arch = RuntimeInformation.OSArchitecture switch
            {
                Architecture.Arm64 => "arm64",
                Architecture.X86 => "x86",
                _ => "x64",
            };
            var url = $"https://go.microsoft.com/fwlink/?LinkID=121721&arch={arch}";

            dir = Directory.CreateTempSubdirectory("wufb_def_").FullName;
            var file = Path.Combine(dir, "mpam-fe.exe");

            say("  Defender: lade mpam-fe.exe …");
            await Net.DownloadAsync(url, file, ct).ConfigureAwait(false);

            if (!Authenticode.IsMicrosoftSigned(file))
            {
                notes.Add("mpam-fe.exe: Signaturprüfung fehlgeschlagen – nicht ausgeführt");
                return (false, string.Join("; ", notes));
            }

            say("  Defender: starte mpam-fe.exe …");
            int rc2 = await Task.Run(() => Proc.Run(file, "", out _, 900_000), ct).ConfigureAwait(false);
            if (rc2 == 0) return (true, "Defender-Signaturen über mpam-fe.exe aktualisiert");
            notes.Add($"mpam-fe.exe Exit-Code {rc2}");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            notes.Add("mpam-fe.exe: " + ex.Message);
        }
        finally
        {
            if (dir != null)
            {
                try { Directory.Delete(dir, recursive: true); } catch { }
            }
        }

        return (false, string.Join("; ", notes));
    }
}
