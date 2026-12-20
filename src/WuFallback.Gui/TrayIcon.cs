using System.Runtime.InteropServices;

namespace WuFallback.Gui;

/// <summary>
/// Symbol im Infobereich der Taskleiste (Shell_NotifyIcon) ohne Zusatzpakete.
/// Die Fensterprozedur des Hauptfensters wird unterklassifiziert, um Klicks zu empfangen;
/// alle Rückrufe kommen auf dem UI-Thread des Fensters an.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    const uint WM_APP_TRAY = 0x8000 + 1;
    const uint WM_NULL = 0x0000;
    const uint WM_LBUTTONUP = 0x0202;
    const uint WM_RBUTTONUP = 0x0205;
    const uint WM_CONTEXTMENU = 0x007B;
    const uint WM_NCDESTROY = 0x0082;

    const uint NIM_ADD = 0, NIM_DELETE = 2;
    const uint NIF_MESSAGE = 0x1, NIF_ICON = 0x2, NIF_TIP = 0x4;

    const uint MF_STRING = 0x0000, MF_SEPARATOR = 0x0800;
    const uint TPM_RIGHTBUTTON = 0x0002, TPM_NONOTIFY = 0x0080, TPM_RETURNCMD = 0x0100;
    const uint IMAGE_ICON = 1, LR_LOADFROMFILE = 0x0010;
    const int SM_CXSMICON = 49;
    const int GWLP_WNDPROC = -4;
    const int IDI_APPLICATION = 32512;

    const uint CmdOpen = 1, CmdExit = 2;

    readonly IntPtr _hwnd;
    readonly string _tip;
    readonly Action _onOpen;
    readonly Action _onExit;
    readonly WndProcDelegate _proc;   // Referenz halten, sonst räumt der GC den Delegate ab
    readonly uint _taskbarCreated;
    readonly IntPtr _oldProc;
    readonly IntPtr _icon;
    readonly bool _ownsIcon;
    bool _added;
    bool _disposed;

    public TrayIcon(IntPtr hwnd, string iconPath, string tip, Action onOpen, Action onExit)
    {
        _hwnd = hwnd;
        _tip = tip.Length > 127 ? tip[..127] : tip;
        _onOpen = onOpen;
        _onExit = onExit;
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");

        int size = GetSystemMetrics(SM_CXSMICON);
        IntPtr loaded = File.Exists(iconPath)
            ? LoadImage(IntPtr.Zero, iconPath, IMAGE_ICON, size, size, LR_LOADFROMFILE)
            : IntPtr.Zero;
        _ownsIcon = loaded != IntPtr.Zero;
        _icon = _ownsIcon ? loaded : LoadIcon(IntPtr.Zero, (IntPtr)IDI_APPLICATION);

        _proc = WndProc;
        _oldProc = SetWindowLongPtr(_hwnd, GWLP_WNDPROC, Marshal.GetFunctionPointerForDelegate(_proc));
        Add();
    }

    void Add()
    {
        var data = NewData();
        data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        data.uCallbackMessage = WM_APP_TRAY;
        data.hIcon = _icon;
        data.szTip = _tip;
        _added = Shell_NotifyIcon(NIM_ADD, ref data);
    }

    NOTIFYICONDATA NewData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _hwnd,
        uID = 1,
    };

    IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_APP_TRAY)
        {
            uint ev = (uint)(lParam.ToInt64() & 0xFFFF);
            if (ev == WM_LBUTTONUP) _onOpen();
            else if (ev == WM_RBUTTONUP || ev == WM_CONTEXTMENU) ShowMenu();
            return IntPtr.Zero;
        }

        if (msg == _taskbarCreated && !_disposed)
        {
            Add(); // Explorer wurde neu gestartet – Symbol erneut anlegen
        }
        else if (msg == WM_NCDESTROY)
        {
            Dispose();
        }

        return CallWindowProc(_oldProc, hWnd, msg, wParam, lParam);
    }

    void ShowMenu()
    {
        IntPtr menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;
        try
        {
            AppendMenu(menu, MF_STRING, (UIntPtr)CmdOpen, "WuFallback öffnen");
            AppendMenu(menu, MF_SEPARATOR, UIntPtr.Zero, null);
            AppendMenu(menu, MF_STRING, (UIntPtr)CmdExit, "Beenden");

            GetCursorPos(out var pt);
            SetForegroundWindow(_hwnd); // sonst schließt sich das Menü nicht bei Klick daneben
            uint cmd = TrackPopupMenuEx(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD | TPM_NONOTIFY, pt.X, pt.Y, _hwnd, IntPtr.Zero);
            PostMessage(_hwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);

            if (cmd == CmdOpen) _onOpen();
            else if (cmd == CmdExit) _onExit();
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_added)
        {
            var data = NewData();
            Shell_NotifyIcon(NIM_DELETE, ref data);
            _added = false;
        }
        if (_oldProc != IntPtr.Zero && IsWindow(_hwnd))
        {
            SetWindowLongPtr(_hwnd, GWLP_WNDPROC, _oldProc);
        }
        if (_ownsIcon && _icon != IntPtr.Zero)
        {
            DestroyIcon(_icon);
        }
    }

    // ───────────────────────── Win32 ─────────────────────────

    delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern bool Shell_NotifyIcon(uint dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr LoadImage(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);

    [DllImport("user32.dll")]
    static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool AppendMenu(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern uint TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
