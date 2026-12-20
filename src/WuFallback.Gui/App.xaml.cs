using Microsoft.UI.Xaml;
using WuFallback.Core;

namespace WuFallback.Gui;

public partial class App : Application
{
    const string MutexName = @"Local\WuFallback.Gui.Instance";
    const string ShowEventName = @"Local\WuFallback.Gui.Show";

    static Mutex? _mutex;               // bis zum Prozessende gehalten
    EventWaitHandle? _showEvent;
    MainWindow? _window;

    public App()
    {
        if (!AcquireSingleInstance())
        {
            Environment.Exit(0);
        }

        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            Log.Write($"Unbehandelter Fehler: {e.Message}");
            e.Handled = true;
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        StartShowListener(_window);
        _window.ShowInitially(HasArg("--minimized"));
    }

    static bool HasArg(string name) =>
        Environment.GetCommandLineArgs().Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Nur eine Instanz: eine zweite Instanz holt das Fenster der ersten nach vorn und beendet sich.</summary>
    bool AcquireSingleInstance()
    {
        try
        {
            _mutex = new Mutex(true, MutexName, out bool created);
            if (created)
            {
                _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
                return true;
            }
        }
        catch (UnauthorizedAccessException)
        {
            // Mutex gehört einer Instanz mit anderen Rechten – gilt ebenfalls als „läuft schon“.
        }

        if (!HasArg("--minimized"))
        {
            try
            {
                using var ev = EventWaitHandle.OpenExisting(ShowEventName);
                ev.Set();
            }
            catch { }
        }
        return false;
    }

    void StartShowListener(MainWindow window)
    {
        var ev = _showEvent;
        if (ev is null) return;

        new Thread(() =>
        {
            while (ev.WaitOne()) window.RequestShow();
        })
        { IsBackground = true, Name = "WuFallback.ShowSignal" }.Start();
    }
}
