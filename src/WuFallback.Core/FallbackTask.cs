using System.Security;
using System.Text;

namespace WuFallback.Core;

/// <summary>
/// Geplante Aufgabe, die WuFallback.Cli.exe --auto startet, sobald Windows Update einen Fehler
/// ins Ereignisprotokoll schreibt (läuft als SYSTEM, 2 Minuten verzögert). Kein Hintergrunddienst.
/// </summary>
public static class FallbackTask
{
    public const string TaskName = "WuFallback";

    public static string CliPath => Path.Combine(AppContext.BaseDirectory, "WuFallback.Cli.exe");

    public static bool Exists() =>
        Proc.Run("schtasks.exe", $"/Query /TN \"{TaskName}\"", out _, 30_000) == 0;

    public static (bool Ok, string Message) Install(string cliPath)
    {
        if (!File.Exists(cliPath))
            return (false, $"{cliPath} nicht gefunden – GUI und CLI müssen im selben Ordner liegen.");

        var xml = BuildXml(cliPath);
        var tmp = Path.Combine(Path.GetTempPath(), $"wufb_{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(tmp, xml, Encoding.Unicode); // schtasks erwartet UTF-16
            int rc = Proc.Run("schtasks.exe", $"/Create /TN \"{TaskName}\" /XML \"{tmp}\" /F", out var output, 30_000);
            return (rc == 0, output.Trim());
        }
        finally
        {
            try { File.Delete(tmp); } catch { }
        }
    }

    public static (bool Ok, string Message) Remove()
    {
        int rc = Proc.Run("schtasks.exe", $"/Delete /TN \"{TaskName}\" /F", out var output, 30_000);
        return (rc == 0, output.Trim());
    }

    static string BuildXml(string cliPath)
    {
        const string path = "Microsoft-Windows-WindowsUpdateClient/Operational";
        var subscription =
            $"<QueryList><Query Id=\"0\" Path=\"{path}\">" +
            $"<Select Path=\"{path}\">*[System[(Level=2)]]</Select></Query></QueryList>";

        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>WuFallback: springt ein, wenn Windows Update einen Fehler protokolliert.</Description>
              </RegistrationInfo>
              <Triggers>
                <EventTrigger>
                  <Enabled>true</Enabled>
                  <Subscription>{SecurityElement.Escape(subscription)}</Subscription>
                  <Delay>PT2M</Delay>
                </EventTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>S-1-5-18</UserId>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>true</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>true</RunOnlyIfNetworkAvailable>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <ExecutionTimeLimit>PT2H</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{SecurityElement.Escape(cliPath)}</Command>
                  <Arguments>--auto</Arguments>
                </Exec>
              </Actions>
            </Task>
            """;
    }
}
