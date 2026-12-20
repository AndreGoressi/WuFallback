using System.Collections.ObjectModel;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WuFallback.Core;

namespace WuFallback.Gui;

public sealed partial class MainWindow : Window
{
    readonly ObservableCollection<UpdateRow> _rows = new();
    readonly UpdateEngine _engine = new();
    CancellationTokenSource? _cts;
    bool _switchInternal;

    public MainWindow()
    {
        InitializeComponent();

        Title = "WuFallback";
        SystemBackdrop = new MicaBackdrop();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1300, 900));

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "WuFallback.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
        }

        UpdateList.ItemsSource = _rows;
        _rows.CollectionChanged += (_, _) =>
            EmptyHint.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        Log.Line += OnLog;
        Closed += (_, _) => Log.Line -= OnLog;

        _switchInternal = true;
        FallbackSwitch.IsOn = FallbackTask.Exists();
        _switchInternal = false;

        _ = RefreshErrorHintAsync();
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
}
