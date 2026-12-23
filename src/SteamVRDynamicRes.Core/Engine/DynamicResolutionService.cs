using System.Diagnostics;
using SteamVRDynamicRes.Core.Localization;
using SteamVRDynamicRes.Core.Models;
using SteamVRDynamicRes.Core.Monitoring;
using SteamVRDynamicRes.Core.OpenVr;

namespace SteamVRDynamicRes.Core.Engine;

/// <summary>
/// Background 500ms loop tying together multi-vendor GPU telemetry (NVML / AMD ADLX / Windows PDH),
/// OpenVR compositor &amp; settings, SteamVR auto-launch manifest path repair, and DynamicResolutionController.
/// </summary>
public sealed class DynamicResolutionService : IDisposable
{
    private readonly IGpuMonitor _gpuMonitor;
    private readonly CompositeGpuMonitor? _compositeMonitor;
    private readonly ISteamVrClient _vrClient;
    private readonly DynamicResolutionController _controller = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly object _sync = new();

    private DynamicResConfig _config;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private string? _lastActionMessage;
    private bool? _pendingAutoLaunchDesired;
    private bool _steamVrAutoLaunchEnabled;
    private bool _disposed;

    public event Action<TelemetrySnapshot>? TelemetryUpdated;
    public event Action<string>? LogMessage;
    public event Action<bool, string>? AutoLaunchStateChanged;
    public event Action? ExitRequested;

    public DynamicResolutionService(
        DynamicResConfig config,
        IGpuMonitor? gpuMonitor = null,
        ISteamVrClient? vrClient = null)
    {
        _config = config.Clone();
        _config.Sanitize();

        if (gpuMonitor == null)
        {
            _compositeMonitor = new CompositeGpuMonitor(
                () => GetConfigSnapshot().GpuMonitorMode,
                () => GetConfigSnapshot().SelectedGpuLuid);
            _gpuMonitor = _compositeMonitor;
        }
        else
        {
            _gpuMonitor = gpuMonitor;
        }

        _vrClient = vrClient ?? new OpenVrClient();
        _vrClient.Connected += OnSteamVrConnected;
        _vrClient.SteamVrQuitPending += OnSteamVrQuitPending;
        _vrClient.SteamVrQuitRequested += OnSteamVrQuitRequested;
    }

    public IReadOnlyList<GpuAdapterInfo> AvailableAdapters =>
        _compositeMonitor?.AvailableAdapters ?? DxgiAdapterEnumerator.EnumerateHardwareAdapters();

    public bool IsSteamVrAutoLaunchEnabled => _steamVrAutoLaunchEnabled;

    public DynamicResConfig GetConfigSnapshot()
    {
        lock (_sync)
        {
            return _config.Clone();
        }
    }

    public void UpdateConfig(DynamicResConfig newConfig)
    {
        bool startMinimizedChanged;
        bool startMinimized;
        lock (_sync)
        {
            startMinimizedChanged = _config.StartMinimizedWithSteamVr != newConfig.StartMinimizedWithSteamVr;
            _config = newConfig.Clone();
            _config.Sanitize();
            startMinimized = _config.StartMinimizedWithSteamVr;
        }

        if (startMinimizedChanged)
        {
            // Keep manifest arguments in sync immediately even if SteamVR is not running yet.
            SteamVrAutoLaunchManager.WriteManifestFile(
                SteamVrAutoLaunchManager.GetCurrentManifestPath(),
                SteamVrAutoLaunchManager.GetCurrentExecutablePath(),
                startMinimized);
            if (_vrClient.IsConnected)
            {
                lock (_sync)
                {
                    if (_vrClient.TrySyncAutoLaunch(null, startMinimized, out var enabled, out var status))
                    {
                        _steamVrAutoLaunchEnabled = enabled;
                        AutoLaunchStateChanged?.Invoke(enabled, status);
                    }
                }
            }
        }
    }

    public void Start()
    {
        if (_loopTask != null) return;
        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token));
    }

    public bool TrySetSteamVrAutoLaunch(bool enabled, out string status)
    {
        lock (_sync)
        {
            var startMin = _config.StartMinimizedWithSteamVr;
            if (!_vrClient.IsConnected)
            {
                // Persist intent and update local manifest; will auto-sync the moment SteamVR connects.
                _pendingAutoLaunchDesired = enabled;
                _steamVrAutoLaunchEnabled = enabled;
                SteamVrAutoLaunchManager.WriteManifestFile(
                    SteamVrAutoLaunchManager.GetCurrentManifestPath(),
                    SteamVrAutoLaunchManager.GetCurrentExecutablePath(),
                    startMin);
                status = AppStrings.Tr("Will apply when SteamVR connects", "待连接 SteamVR 后自动生效", "SteamVR 接続後に反映");
                AutoLaunchStateChanged?.Invoke(enabled, status);
                return false;
            }

            var ok = _vrClient.TrySyncAutoLaunch(enabled, startMin, out var resulting, out status);
            if (ok)
            {
                _pendingAutoLaunchDesired = null;
                _steamVrAutoLaunchEnabled = resulting;
            }

            AutoLaunchStateChanged?.Invoke(_steamVrAutoLaunchEnabled, status);
            EmitLog(status);
            return ok;
        }
    }

    public bool TrySetManualResolution(int percent, out string message)
    {
        lock (_sync)
        {
            var clamped = Math.Clamp(percent, 20, 300);
            if (!_vrClient.TrySetResolutionPercent(clamped, out var error))
            {
                message = $"设置失败: {error}";
                EmitLog(message);
                return false;
            }

            _controller.NotifyManualOverride(clamped, _clock.Elapsed.TotalSeconds);
            message = AppStrings.Tr($"Manual {clamped}%", $"手动设为 {clamped}%", $"手動設定 {clamped}%");
            _lastActionMessage = message;
            EmitLog(message);
            return true;
        }
    }

    public bool TryRestoreOriginalResolution(out string message)
    {
        lock (_sync)
        {
            var ok = _vrClient.TryRestoreOriginalResolution(out message);
            _controller.Reset();
            _lastActionMessage = ok ? AppStrings.Tr("Restored original", "已还原原始分辨率", "元の解像度に復元") : message;
            EmitLog(message);
            return ok;
        }
    }

    private void OnSteamVrConnected()
    {
        // Automatically repair moved manifest path and sync auto-launch preference upon SteamVR connect.
        var desired = _pendingAutoLaunchDesired;
        var startMin = _config.StartMinimizedWithSteamVr;
        if (_vrClient.TrySyncAutoLaunch(desired, startMin, out var resulting, out var status))
        {
            _pendingAutoLaunchDesired = null;
            _steamVrAutoLaunchEnabled = resulting;
            AutoLaunchStateChanged?.Invoke(resulting, status);
        }
        else if (_vrClient.TryGetAutoLaunch(out var current))
        {
            _steamVrAutoLaunchEnabled = current;
            AutoLaunchStateChanged?.Invoke(current, string.Empty);
        }
    }

    private void OnSteamVrQuitPending()
    {
        if (_config.RestoreOriginalOnExit && _vrClient.IsConnected)
        {
            _vrClient.TryRestoreOriginalResolution(out _);
        }
    }

    private void OnSteamVrQuitRequested()
    {
        if (_config.ExitWithSteamVr)
        {
            ExitRequested?.Invoke();
        }
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        try
        {
            TickOnce();
            while (await timer.WaitForNextTickAsync(ct))
            {
                TickOnce();
            }
        }
        catch (OperationCanceledException)
        {
            // Normal stop.
        }
    }

    private void TickOnce()
    {
        TelemetrySnapshot snapshot;
        lock (_sync)
        {
            var cfg = _config.Clone();
            var gpu = _gpuMonitor.Sample(cfg.GpuIndex);
            var vr = _vrClient.Poll();
            var nowSec = _clock.Elapsed.TotalSeconds;

            var decision = _controller.Step(nowSec, cfg, gpu, vr);
            var currentRes = vr.CurrentResolutionPercent;

            if (decision.IsResolutionChanged && decision.TargetResolutionPercent is int targetPct)
            {
                if (_vrClient.TrySetResolutionPercent(targetPct, out var err))
                {
                    currentRes = targetPct;
                    _lastActionMessage = decision.Reason;
                    EmitLog(decision.Reason);
                }
                else
                {
                    var failMsg = $"应用分辨率失败: {err}";
                    _lastActionMessage = failMsg;
                    EmitLog(failMsg);
                }
            }

            snapshot = new TelemetrySnapshot(
                Timestamp: DateTimeOffset.Now,
                Gpu: gpu,
                SteamVr: vr,
                State: decision.State,
                SmoothedGpuPercent: decision.SmoothedGpuPercent,
                CurrentResolutionPercent: currentRes,
                OriginalResolutionPercent: _vrClient.OriginalResolutionPercent,
                StatusReason: decision.Reason,
                LastActionMessage: _lastActionMessage);
        }

        TelemetryUpdated?.Invoke(snapshot);
    }

    private void EmitLog(string msg)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {msg}";
        LogMessage?.Invoke(line);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _vrClient.Connected -= OnSteamVrConnected;
        _vrClient.SteamVrQuitPending -= OnSteamVrQuitPending;
        _vrClient.SteamVrQuitRequested -= OnSteamVrQuitRequested;

        try
        {
            _cts?.Cancel();
            _loopTask?.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // Ignore cancellation/wait race.
        }

        lock (_sync)
        {
            if (_config.RestoreOriginalOnExit && _vrClient.IsConnected)
            {
                _vrClient.TryRestoreOriginalResolution(out _);
            }
        }

        _cts?.Dispose();
        _vrClient.Dispose();
        _gpuMonitor.Dispose();
    }
}
