namespace WuFallback.Core;

/// <summary>HRESULT-Formatierung und kurze Hinweise zu häufigen Windows-Update-Fehlern.</summary>
public static class Hr
{
    public static string Hex(int hr) => $"0x{unchecked((uint)hr):X8}";

    public static string Hint(int hr) => unchecked((uint)hr) switch
    {
        0x80070422 => "Der Dienst „Windows Update“ ist deaktiviert (Starttyp). WuFallback aktiviert ihn nicht automatisch.",
        0x80004002 => "E_NOINTERFACE – meist beschädigte Update-Komponenten: „--reset“ ausführen, danach sfc /scannow und DISM /Online /Cleanup-Image /RestoreHealth.",
        0x80072EE2 or 0x80072EFD or 0x80072EFE or 0x8024402C or 0x8024401C
            => "Netzwerk-/Proxy-Problem beim Erreichen der Update-Server.",
        0x80240034 => "Download fehlgeschlagen (WU_E_DOWNLOAD_FAILED).",
        0x80070005 => "Zugriff verweigert – als Administrator ausführen.",
        _ => ""
    };
}
