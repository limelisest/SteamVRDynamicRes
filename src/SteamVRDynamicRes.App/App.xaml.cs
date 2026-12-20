using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace SteamVRDynamicRes.App;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;

    public App()
    {
        DispatcherUnhandledException += OnUnhandledException;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        var isScreenshotMode = e.Args.Any(a => string.Equals(a, "--screenshot", StringComparison.OrdinalIgnoreCase));
        if (!isScreenshotMode)
        {
            _singleInstanceMutex = new Mutex(true, @"Local\SteamVRDynamicRes_SingleInstance_v1", out var createdNew);
            if (!createdNew)
            {
                Shutdown(0);
                return;
            }
        }

        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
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
