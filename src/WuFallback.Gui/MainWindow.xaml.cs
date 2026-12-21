using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Media;
using WuFallback.Core;

namespace WuFallback.Gui;

public sealed partial class MainWindow : Window
{
    readonly ObservableCollection<UpdateRow> _rows = new();
    readonly UpdateEngine _engine = new();
    CancellationTokenSource? _cts;
    bool _switchInternal;

    readonly AppSettings _settings = AppSettings.Load();
    readonly Microsoft.UI.Dispatching.DispatcherQueue _dispatcher;
    TrayIcon? _tray;
    bool _reallyExit;

    IntPtr _hIconSmall;
    IntPtr _hIconBig;

    public MainWindow()
    {
        InitializeComponent();
        _dispatcher = DispatcherQueue;

        Title = "WuFallback";
        SystemBackdrop = new MicaBackdrop();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1800, 1100));

        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall; // Standard oder Tall
        SetTitleBar(AppTitleBar);

        var titleIconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "WuFallback.TitleBar.ico");
        if (File.Exists(titleIconPath))
        {
            AppWindow.SetIcon(titleIconPath);
            ApplyWin32Icon(titleIconPath);
        }

        UpdateList.ItemsSource = _rows;
        _rows.CollectionChanged += (_, _) =>
            EmptyHint.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        Log.Line += OnLog;
        Closed += (_, _) =>
        {
            Log.Line -= OnLog;
            _tray?.Dispose();
            if (_hIconSmall != IntPtr.Zero) { DestroyIcon(_hIconSmall); _hIconSmall = IntPtr.Zero; }
            if (_hIconBig != IntPtr.Zero) { DestroyIcon(_hIconBig); _hIconBig = IntPtr.Zero; }
        };
        AppWindow.Closing += OnAppWindowClosing;

        // Autostart und Fallback sind geplante Aufgaben und lassen sich nur als Administrator ändern.
        bool admin = Elevation.IsAdmin();
        FallbackSwitch.IsEnabled = admin;
        AutostartSwitch.IsEnabled = admin;
        AdminBar.IsOpen = !admin;

        _switchInternal = true;
        FallbackSwitch.IsOn = FallbackTask.Exists();
        AutostartSwitch.IsOn = AutostartTask.Exists();
        TraySwitch.IsOn = _settings.MinimizeToTray;
        _switchInternal = false;

        if (_settings.MinimizeToTray) EnsureTray();

        _ = RefreshErrorHintAsync();
    }

    // ───────────────────────── Start, Tray, Beenden ─────────────────────────

    /// <summary>Zeigt das Fenster – oder lässt es bei „--minimized“ im Tray bzw. in der Taskleiste.</summary>
    public void ShowInitially(bool startMinimized)
    {
        if (startMinimized && _tray != null) return; // nur Tray-Symbol, Fenster bleibt unsichtbar

        Activate();
        if (startMinimized && AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Minimize();
        }
    }

    /// <summary>Von einer zweiten Programminstanz angefordert: Fenster nach vorn holen.</summary>
    public void RequestShow() => _dispatcher.TryEnqueue(ShowFromTray);

    void ShowFromTray()
    {
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter presenter && presenter.State == OverlappedPresenterState.Minimized)
        {
            presenter.Restore();
        }
        Activate();
    }

    void ExitApp()
    {
        _reallyExit = true;
        _tray?.Dispose();
        _tray = null;
        Close();
    }

    void EnsureTray()
    {
        if (_tray != null) return;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var iconTrayPath = Path.Combine(AppContext.BaseDirectory, "Assets", "WuFallback.Tray.ico");
        _tray = new TrayIcon(hwnd, iconTrayPath, "WuFallback",
            onOpen: () => _dispatcher.TryEnqueue(ShowFromTray),
            onExit: () => _dispatcher.TryEnqueue(ExitApp));
    }

    void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_reallyExit || !_settings.MinimizeToTray) return;
        args.Cancel = true;
        sender.Hide(); // läuft weiter im Infobereich
    }

    void RevertSwitch(ToggleSwitch toggle)
    {
        _switchInternal = true;
        toggle.IsOn = !toggle.IsOn;
        _switchInternal = false;
    }

    // ───────────────────────── Hilfsfunktionen ─────────────────────────

    void OnLog(string line) => DispatcherQueue.TryEnqueue(() =>
    {
        var text = LogText.Text + line + "\n";
        if (text.Length > 30_000) text = text[^20_000..];
        LogText.Text = text;
        LogScroll.UpdateLayout();
        LogScroll.ChangeView(null, LogScroll.ScrollableHeight, null);
    });

    async Task RefreshErrorHintAsync()
    {
        var errors = await Task.Run(() => WuErrorProbe.Recent(TimeSpan.FromHours(48)));
        ErrorHint.Text = errors.Count == 0
            ? "Windows Update: keine Fehler in den letzten 48 Stunden."
            : $"Windows Update: {errors.Count} Fehler in den letzten 48 Stunden – zuletzt: {errors[0].Summary}";
    }

    void SetBusy(bool busy)
    {
        BusyRing.IsActive = busy;
        CancelBtn.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        SearchBtn.IsEnabled = InstallBtn.IsEnabled = DefenderBtn.IsEnabled = MoreBtn.IsEnabled = !busy;
    }

    async Task RunBusyAsync(Func<CancellationToken, Task> work)
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        SetBusy(true);
        try
        {
            await work(_cts.Token);
        }
        catch (OperationCanceledException)
        {
            Log.Write("Abgebrochen.");
            StatusText.Text = "Abgebrochen.";
        }
        catch (Exception ex)
        {
            Log.Write($"Fehler: {ex.Message}");
            StatusText.Text = ex.Message;
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            SetBusy(false);
        }
    }

    // ───────────────────────── Aktionen ─────────────────────────

    async void OnSearch(object sender, RoutedEventArgs e) => await RunBusyAsync(async ct =>
    {
        StatusText.Text = "Suche läuft …";
        _rows.Clear();
        var items = await _engine.SearchAsync(includeDrivers: false, ct);
        foreach (var item in items) _rows.Add(new UpdateRow(item));
        StatusText.Text = items.Count == 0 ? "Keine ausstehenden Updates." : $"{items.Count} Update(s) gefunden.";
    });

    async void OnInstall(object sender, RoutedEventArgs e) => await RunBusyAsync(async ct =>
    {
        var selected = _rows.Where(r => r.IsSelected).ToList();
        if (selected.Count == 0)
        {
            StatusText.Text = "Nichts ausgewählt.";
            return;
        }

        var progress = new Progress<string>(msg => StatusText.Text = msg);
        var outcomes = await _engine.InstallAsync(selected.Select(r => r.Item).ToList(), progress, ct);

        int ok = 0;
        foreach (var (row, outcome) in selected.Zip(outcomes))
        {
            if (!outcome.Success) continue;
            ok++;
            _rows.Remove(row);
        }

        var reboot = outcomes.Any(o => o.RebootRequired) ? " Neustart erforderlich." : "";
        StatusText.Text = ok == outcomes.Count
            ? $"Fertig – {ok} Update(s) installiert.{reboot}"
            : $"{ok}/{outcomes.Count} installiert – Details im Protokoll.{reboot}";
    });

    async void OnDefender(object sender, RoutedEventArgs e) => await RunBusyAsync(async ct =>
    {
        StatusText.Text = "Aktualisiere Defender-Signaturen …";
        var (ok, detail) = await DefenderFallback.RunAsync(m => Log.Write(m), ct);
        Log.Write(ok ? $"✔ {detail}" : $"✖ {detail}");
        StatusText.Text = ok ? detail : $"Fehlgeschlagen: {detail}";
    });

    async void OnReset(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Update-Komponenten zurücksetzen?",
            Content = "Die Dienste von Windows Update werden kurz angehalten, die Ordner SoftwareDistribution und " +
                      "catroot2 umbenannt (Sicherung bleibt erhalten) und die Dienste wieder gestartet.",
            PrimaryButtonText = "Zurücksetzen",
            CloseButtonText = "Abbrechen",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        await RunBusyAsync(async ct =>
        {
            StatusText.Text = "Setze Komponenten zurück …";
            var ok = await Repair.ResetComponentsAsync(ct);
            StatusText.Text = ok ? "Komponenten zurückgesetzt." : "Zurücksetzen nur teilweise gelungen – siehe Protokoll.";
        });
    }

    void OnOpenLog(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!File.Exists(Log.FilePath)) Log.Write("Protokoll angelegt.");
            Process.Start(new ProcessStartInfo(Log.FilePath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    void OnCancel(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        StatusText.Text = "Abbruch angefordert – wirkt nach dem aktuellen Schritt.";
    }

    void OnFallbackToggled(object sender, RoutedEventArgs e)
    {
        if (_switchInternal) return;

        if (!Elevation.IsAdmin())
        {
            RevertSwitch(FallbackSwitch);
            StatusText.Text = "Der Fallback lässt sich nur als Administrator ändern.";
            return;
        }

        var (ok, message) = FallbackSwitch.IsOn
            ? FallbackTask.Install(FallbackTask.CliPath)
            : FallbackTask.Remove();

        Log.Write(ok
            ? (FallbackSwitch.IsOn ? "Fallback aktiviert (geplante Aufgabe eingerichtet)." : "Fallback deaktiviert (Aufgabe entfernt).")
            : $"Fehler bei der geplanten Aufgabe: {message}");

        if (!ok)
        {
            _switchInternal = true;
            FallbackSwitch.IsOn = !FallbackSwitch.IsOn;
            _switchInternal = false;
            StatusText.Text = message;
        }
    }

    void OnAutostartToggled(object sender, RoutedEventArgs e)
    {
        if (_switchInternal) return;

        if (!Elevation.IsAdmin())
        {
            RevertSwitch(AutostartSwitch);
            StatusText.Text = "Autostart lässt sich nur einstellen, wenn WuFallback als Administrator gestartet wurde.";
            return;
        }

        bool on = AutostartSwitch.IsOn;
        var (ok, message) = on
            ? AutostartTask.Install(Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "WuFallback.exe"))
            : AutostartTask.Remove();

        Log.Write(ok
            ? (on ? "Autostart aktiviert (startet minimiert bei der Anmeldung, ohne UAC-Abfrage)." : "Autostart deaktiviert.")
            : $"Fehler beim Autostart: {message}");

        if (!ok)
        {
            RevertSwitch(AutostartSwitch);
            StatusText.Text = message;
        }
    }

    void OnTrayToggled(object sender, RoutedEventArgs e)
    {
        if (_switchInternal) return;

        _settings.MinimizeToTray = TraySwitch.IsOn;
        _settings.Save();

        if (_settings.MinimizeToTray)
        {
            EnsureTray();
            Log.Write("Infobereich aktiviert: Schließen minimiert in den Tray.");
        }
        else
        {
            _tray?.Dispose();
            _tray = null;
            Log.Write("Infobereich deaktiviert: Schließen beendet das Programm.");
        }
    }

    // ───────────────────────── Win32 Icon-Fallback ─────────────────────────

    const int WM_SETICON = 0x0080;
    const int ICON_SMALL = 0;
    const int ICON_BIG = 1;
    const uint IMAGE_ICON = 1;
    const uint LR_LOADFROMFILE = 0x0010;

    void ApplyWin32Icon(string icoPath)
    {
        if (!File.Exists(icoPath)) return;

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var hSmall = LoadImage(IntPtr.Zero, icoPath, IMAGE_ICON, 16, 16, LR_LOADFROMFILE);
        var hBig = LoadImage(IntPtr.Zero, icoPath, IMAGE_ICON, 32, 32, LR_LOADFROMFILE);

        if (hSmall != IntPtr.Zero)
        {
            SendMessage(hwnd, WM_SETICON, (IntPtr)ICON_SMALL, hSmall);
            if (_hIconSmall != IntPtr.Zero) DestroyIcon(_hIconSmall);
            _hIconSmall = hSmall;
        }

        if (hBig != IntPtr.Zero)
        {
            SendMessage(hwnd, WM_SETICON, (IntPtr)ICON_BIG, hBig);
            if (_hIconBig != IntPtr.Zero) DestroyIcon(_hIconBig);
            _hIconBig = hBig;
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    static extern IntPtr LoadImage(IntPtr hInst, string lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr hIcon);
}
