using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace SteamVRDynamicRes.App;

public partial class App : System.Windows.Application
{
    private const string MutexName = @"Local\SteamVRDynamicRes_SingleInstance_v1";
    private const string WakeEventName = @"Local\SteamVRDynamicRes_ShowWindow_v1";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _wakeEvent;
    private CancellationTokenSource? _wakeListenerCts;

    public static event Action? WakeWindowRequested;

    public App()
    {
        DispatcherUnhandledException += OnUnhandledException;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        var isScreenshotMode = e.Args.Any(a => string.Equals(a, "--screenshot", StringComparison.OrdinalIgnoreCase));
        var isMinimizedLaunch = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

        if (!isScreenshotMode)
        {
            _singleInstanceMutex = new Mutex(true, MutexName, out var createdNew);
            if (!createdNew)
            {
                if (!isMinimizedLaunch)
                {
                    TrySignalExistingInstanceToShow();
                }

                Shutdown(0);
                return;
            }

            StartWakeListener();
        }

        base.OnStartup(e);
    }

    private static void TrySignalExistingInstanceToShow()
    {
        try
        {
            using var ev = EventWaitHandle.OpenExisting(WakeEventName);
            ev.Set();
        }
        catch
        {
            // Ignore if existing instance has not initialized wake handle yet.
        }
    }

    private void StartWakeListener()
    {
        try
        {
            _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
            _wakeListenerCts = new CancellationTokenSource();
            var token = _wakeListenerCts.Token;

            Task.Run(() =>
            {
                var handles = new WaitHandle[] { _wakeEvent, token.WaitHandle };
                while (!token.IsCancellationRequested)
                {
                    var idx = WaitHandle.WaitAny(handles);
                    if (idx == 0)
                    {
                        WakeWindowRequested?.Invoke();
                    }
                    else
                    {
                        break;
                    }
                }
            }, token);
        }
        catch
        {
            // Ignore wake listener init failure.
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _wakeListenerCts?.Cancel();
            _wakeEvent?.Dispose();
            _wakeListenerCts?.Dispose();
        }
        catch
        {
            // Ignore cleanup race.
        }

        try
        {
            _singleInstanceMutex?.ReleaseMutex();
        }
        catch
        {
            // Ignore mutex release race.
        }
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            var logPath = System.IO.Path.Combine(AppContext.BaseDirectory, "crash.log");
            System.IO.File.AppendAllText(logPath, $"[{DateTime.Now:O}] {e.Exception}\r\n");
        }
        catch
        {
            // Ignore logging error.
        }
    }
}
