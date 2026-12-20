using System.Security;
using System.Security.Principal;
using System.Text;

namespace WuFallback.Core;

/// <summary>
/// Autostart ohne UAC-Abfrage: eine geplante Aufgabe bei der Anmeldung des aktuellen Benutzers mit
/// höchsten Rechten. Sie startet WuFallback.exe mit --minimized. Einrichten und Entfernen geht nur als Administrator.
/// </summary>
public static class AutostartTask
{
    public const string TaskName = "WuFallback-Autostart";

    public static bool Exists() =>
        Proc.Run("schtasks.exe", $"/Query /TN \"{TaskName}\"", out _, 30_000) == 0;

    public static (bool Ok, string Message) Install(string exePath)
    {
        if (!Elevation.IsAdmin())
            return (false, "Autostart lässt sich nur als Administrator einrichten.");
        if (!File.Exists(exePath))
            return (false, $"{exePath} nicht gefunden.");

        var xml = BuildXml(exePath, WindowsIdentity.GetCurrent().Name);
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
        if (!Elevation.IsAdmin())
            return (false, "Autostart lässt sich nur als Administrator entfernen.");

        int rc = Proc.Run("schtasks.exe", $"/Delete /TN \"{TaskName}\" /F", out var output, 30_000);
        return (rc == 0, output.Trim());
    }

    static string BuildXml(string exePath, string user)
    {
        var dir = Path.GetDirectoryName(exePath) ?? "";
        var u = SecurityElement.Escape(user);

        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>WuFallback beim Anmelden minimiert starten (ohne UAC-Abfrage).</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{u}</UserId>
                  <Delay>PT15S</Delay>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{u}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>false</StartWhenAvailable>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{SecurityElement.Escape(exePath)}</Command>
                  <Arguments>--minimized</Arguments>
                  <WorkingDirectory>{SecurityElement.Escape(dir)}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;
    }
}
