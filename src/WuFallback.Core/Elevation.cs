using System.Security.Principal;

namespace WuFallback.Core;

public static class Elevation
{
    /// <summary>True, wenn der Prozess mit Administratorrechten (erhöht) läuft.</summary>
    public static bool IsAdmin()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
}
