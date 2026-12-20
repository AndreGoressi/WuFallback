using System.Diagnostics;
using System.Text;

namespace WuFallback.Core;

/// <summary>Kleine Hilfe zum Starten von Prozessen ohne Fenster.</summary>
public static class Proc
{
    public static int Run(string file, string args, out string output, int timeoutMs = 120_000)
    {
        var psi = new ProcessStartInfo(file, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        var sb = new StringBuilder();
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Konnte {file} nicht starten.");
        p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        if (!p.WaitForExit(timeoutMs))
        {
            try { p.Kill(entireProcessTree: true); } catch { }
            lock (sb) output = sb.ToString();
            return -1;
        }

        p.WaitForExit(); // Ausgabepuffer leeren
        lock (sb) output = sb.ToString();
        return p.ExitCode;
    }
}
