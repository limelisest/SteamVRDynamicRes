using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using SteamVRDynamicRes.Core.Models;
using Valve.VR;

namespace SteamVRDynamicRes.Core.OpenVr;

/// <summary>
/// Connects to SteamVR as a background utility (never launches SteamVR on its own),
/// polls compositor frame timings &amp; active scene application, and updates supersampleScale live.
/// </summary>
public sealed class OpenVrClient : ISteamVrClient
{
    private readonly RestoreBackupStore _backupStore;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private bool _connected;
    private bool _disposed;
    private double _lastConnectAttemptSec = -10.0;
    private double _lastVrServerCheckSec;
    private uint _lastFrameIndex;
    private double _lastFrameAdvanceSec;
    private uint _lastNumLoading;
    private double _smoothedFps;
    private SteamVrResolutionBackup? _backup;

    public OpenVrClient(RestoreBackupStore? backupStore = null)
    {
        _backupStore = backupStore ?? new RestoreBackupStore();
        _backup = _backupStore.Load();
    }

    public bool IsConnected => _connected;

    public event Action? Connected;
    public event Action? SteamVrQuitPending;
    public event Action? SteamVrQuitRequested;

    public int? OriginalResolutionPercent =>
        _backup is { HadSupersampleScale: true, OriginalSupersampleScale: > 0.05f }
            ? (int)Math.Round(_backup.OriginalSupersampleScale * 100.0)
            : null;

    public SteamVrFrameSnapshot Poll()
    {
        if (_disposed)
        {
            return SteamVrFrameSnapshot.Disconnected("客户端已释放");
        }

        if (!_connected)
        {
            if (_clock.Elapsed.TotalSeconds - _lastConnectAttemptSec < 2.0)
            {
                return SteamVrFrameSnapshot.Disconnected("等待 SteamVR 启动...");
            }

            _lastConnectAttemptSec = _clock.Elapsed.TotalSeconds;
            if (!TryConnect(out var connectStatus))
            {
                return SteamVrFrameSnapshot.Disconnected(connectStatus);
            }
        }

        var vrSystem = OpenVR.System;
        var compositor = OpenVR.Compositor;
        var settings = OpenVR.Settings;
        var apps = OpenVR.Applications;

        if (vrSystem == null || compositor == null || settings == null)
        {
            Disconnect();
            SteamVrQuitRequested?.Invoke();
            return SteamVrFrameSnapshot.Disconnected("SteamVR 接口失效，等待重连...");
        }

        // Drain VR events and gracefully disconnect immediately if SteamVR is shutting down.
        var evt = new VREvent_t();
        var evtSize = (uint)Marshal.SizeOf<VREvent_t>();
        while (vrSystem.PollNextEvent(ref evt, evtSize))
        {
            if (evt.eventType == (uint)EVREventType.VREvent_Quit)
            {
                // Allow caller to restore original supersampleScale while OpenVR settings are still alive.
                try
                {
                    SteamVrQuitPending?.Invoke();
                }
                catch
                {
                    // Never block SteamVR quit acknowledgement.
                }

                try
                {
                    vrSystem.AcknowledgeQuit_Exiting();
                }
                catch
                {
                    // Ignore ack failure during teardown.
                }

                Disconnect();
                SteamVrQuitRequested?.Invoke();
                return SteamVrFrameSnapshot.Disconnected("SteamVR 正在退出");
            }
        }

        // Fallback watchdog: if vrserver vanished abruptly without delivering VREvent_Quit,
        // detect it within 1.5s so background app never lingers as a zombie blocking next SteamVR auto-launch.
        var pollNowSec = _clock.Elapsed.TotalSeconds;
        if (pollNowSec - _lastVrServerCheckSec >= 1.5)
        {
            _lastVrServerCheckSec = pollNowSec;
            if (!IsVrServerProcessRunning())
            {
                Disconnect();
                SteamVrQuitRequested?.Invoke();
                return SteamVrFrameSnapshot.Disconnected("SteamVR 已关闭");
            }
        }

        var propErr = ETrackedPropertyError.TrackedProp_Success;
        var refreshRate = vrSystem.GetFloatTrackedDeviceProperty(
            OpenVR.k_unTrackedDeviceIndex_Hmd,
            ETrackedDeviceProperty.Prop_DisplayFrequency_Float,
            ref propErr);
        if (propErr != ETrackedPropertyError.TrackedProp_Success || refreshRate < 30f || refreshRate > 240f)
        {
            refreshRate = 90f;
        }

        uint scenePid = 0;
        string sceneAppKey = string.Empty;
        if (apps != null)
        {
            scenePid = apps.GetCurrentSceneProcessId();
            if (scenePid != 0)
            {
                var sb = new StringBuilder(128);
                var appErr = apps.GetApplicationKeyByProcessId(scenePid, sb, (uint)sb.Capacity);
                if (appErr == EVRApplicationError.None)
                {
                    sceneAppKey = sb.ToString();
                }
                else
                {
                    sceneAppKey = $"pid:{scenePid}";
                }
            }
        }

        var timing = new Compositor_FrameTiming
        {
            m_nSize = (uint)Marshal.SizeOf<Compositor_FrameTiming>()
        };
        var hasTiming = compositor.GetFrameTiming(ref timing, 0);

        float gpuFrameMs = 0f;
        float cpuFrameMs = 0f;
        bool isReprojecting = false;
        bool isLoading = false;
        var nowSec = _clock.Elapsed.TotalSeconds;

        var cumulativeStats = new Compositor_CumulativeStats();
        compositor.GetCumulativeStats(ref cumulativeStats, (uint)Marshal.SizeOf<Compositor_CumulativeStats>());
        if (cumulativeStats.m_nNumLoading > _lastNumLoading && _lastNumLoading > 0)
        {
            isLoading = true;
        }
        _lastNumLoading = cumulativeStats.m_nNumLoading;

        if (hasTiming)
        {
            gpuFrameMs = timing.m_flTotalRenderGpuMs;
            cpuFrameMs = Math.Max(0f, timing.m_flClientFrameIntervalMs - timing.m_flWaitForPresentCpuMs);
            if (cpuFrameMs <= 0.1f)
            {
                cpuFrameMs = timing.m_flPresentCallCpuMs + timing.m_flSubmitFrameMs;
            }

            isReprojecting = timing.m_nNumFramePresents > 1 ||
                             timing.m_nNumDroppedFrames > 0 ||
                             (timing.m_nReprojectionFlags & 0x1u) != 0;

            double instantFps = 0;
            if (timing.m_nFrameIndex != _lastFrameIndex)
            {
                if (_lastFrameIndex != 0 && nowSec > _lastFrameAdvanceSec)
                {
                    var dt = nowSec - _lastFrameAdvanceSec;
                    var dFrames = timing.m_nFrameIndex - _lastFrameIndex;
                    if (dt > 0.05 && dFrames > 0 && dFrames < 1000)
                    {
                        instantFps = dFrames / dt;
                    }
                }

                _lastFrameIndex = timing.m_nFrameIndex;
                _lastFrameAdvanceSec = nowSec;
            }
            else if (scenePid != 0 && _lastFrameAdvanceSec > 0 && nowSec - _lastFrameAdvanceSec > 1.5)
            {
                // Active scene app stopped submitting new frames for >1.5s -> likely map loading screen.
                isLoading = true;
            }

            if (instantFps <= 0)
            {
                if (timing.m_nNumFramePresents >= 1)
                {
                    instantFps = refreshRate / timing.m_nNumFramePresents;
                }
                else if (timing.m_flClientFrameIntervalMs > 1.0f && timing.m_flClientFrameIntervalMs < 500f)
                {
                    instantFps = 1000.0 / timing.m_flClientFrameIntervalMs;
                }
            }

            instantFps = Math.Clamp(instantFps, 0, refreshRate * 1.1);
            _smoothedFps = _smoothedFps <= 0.1 ? instantFps : (_smoothedFps * 0.65 + instantFps * 0.35);
        }

        var currentRes = ReadCurrentResolutionPercent(settings);
        uint renderWidth = 0;
        uint renderHeight = 0;
        vrSystem.GetRecommendedRenderTargetSize(ref renderWidth, ref renderHeight);

        return new SteamVrFrameSnapshot(
            Connected: true,
            StatusText: "已连接 SteamVR",
            RefreshRateHz: refreshRate,
            AppFps: Math.Round(_smoothedFps, 1),
            GpuFrameTimeMs: gpuFrameMs,
            CpuFrameTimeMs: cpuFrameMs,
            IsReprojecting: isReprojecting,
            IsLoadingScene: isLoading,
            SceneProcessId: scenePid,
            SceneAppKey: sceneAppKey,
            CurrentResolutionPercent: currentRes,
            RenderWidth: renderWidth,
            RenderHeight: renderHeight);
    }

    public bool TrySetResolutionPercent(int percent, out string error)
    {
        error = string.Empty;
        if (!_connected || OpenVR.Settings == null)
        {
            error = "SteamVR 未连接";
            return false;
        }

        var settings = OpenVR.Settings;
        EnsureBackupCaptured(settings);

        var clamped = Math.Clamp(percent, 20, 300);
        var scale = clamped / 100.0f;

        var boolErr = EVRSettingsError.None;
        settings.SetBool(
            OpenVR.k_pch_SteamVR_Section,
            OpenVR.k_pch_SteamVR_SupersampleManualOverride_Bool,
            true,
            ref boolErr);

        var floatErr = EVRSettingsError.None;
        settings.SetFloat(
            OpenVR.k_pch_SteamVR_Section,
            OpenVR.k_pch_SteamVR_SupersampleScale_Float,
            scale,
            ref floatErr);

        if (floatErr != EVRSettingsError.None)
        {
            error = $"写入 SteamVR supersampleScale 失败: {floatErr}";
            return false;
        }

        return true;
    }

    public bool TryRestoreOriginalResolution(out string statusMessage)
    {
        var backup = _backup ?? _backupStore.Load();
        if (backup == null)
        {
            statusMessage = "无待恢复的原始分辨率记录";
            return false;
        }

        if (!_connected || OpenVR.Settings == null)
        {
            statusMessage = "SteamVR 未连接，备份将保留到下次连接后可恢复";
            return false;
        }

        var settings = OpenVR.Settings;
        var err = EVRSettingsError.None;

        if (backup.HadSupersampleScale && backup.OriginalSupersampleScale > 0.05f)
        {
            settings.SetFloat(
                OpenVR.k_pch_SteamVR_Section,
                OpenVR.k_pch_SteamVR_SupersampleScale_Float,
                backup.OriginalSupersampleScale,
                ref err);
        }

        if (backup.HadManualOverride)
        {
            var boolErr = EVRSettingsError.None;
            settings.SetBool(
                OpenVR.k_pch_SteamVR_Section,
                OpenVR.k_pch_SteamVR_SupersampleManualOverride_Bool,
                backup.OriginalManualOverride,
                ref boolErr);
        }

        _backupStore.Clear();
        _backup = null;

        var restoredPct = (int)Math.Round(backup.OriginalSupersampleScale * 100.0);
        statusMessage = $"已恢复 SteamVR 原始分辨率设置 ({restoredPct}% / ManualOverride={backup.OriginalManualOverride})";
        return err == EVRSettingsError.None;
    }

    public bool TryGetAutoLaunch(out bool enabled)
    {
        enabled = false;
        if (!_connected) return false;
        return SteamVrAutoLaunchManager.TryGetAutoLaunchEnabled(out enabled);
    }

    public bool TrySyncAutoLaunch(bool? desiredAutoLaunch, bool startMinimized, out bool resultingAutoLaunch, out string status)
    {
        return SteamVrAutoLaunchManager.SyncRegistration(desiredAutoLaunch, startMinimized, out resultingAutoLaunch, out status);
    }

    private void EnsureBackupCaptured(CVRSettings settings)
    {
        if (_backup != null) return;

        var boolErr = EVRSettingsError.None;
        var origOverride = settings.GetBool(
            OpenVR.k_pch_SteamVR_Section,
            OpenVR.k_pch_SteamVR_SupersampleManualOverride_Bool,
            ref boolErr);
        var hadOverride = boolErr == EVRSettingsError.None;

        var floatErr = EVRSettingsError.None;
        var origScale = settings.GetFloat(
            OpenVR.k_pch_SteamVR_Section,
            OpenVR.k_pch_SteamVR_SupersampleScale_Float,
            ref floatErr);
        var hadScale = floatErr == EVRSettingsError.None && origScale > 0.05f;
        if (!hadScale)
        {
            origScale = 1.0f;
        }

        _backup = new SteamVrResolutionBackup(
            HadManualOverride: hadOverride,
            OriginalManualOverride: origOverride,
            HadSupersampleScale: hadScale,
            OriginalSupersampleScale: origScale,
            SavedAt: DateTimeOffset.Now);
        _backupStore.Save(_backup);
    }

    private static int ReadCurrentResolutionPercent(CVRSettings settings)
    {
        var err = EVRSettingsError.None;
        var scale = settings.GetFloat(
            OpenVR.k_pch_SteamVR_Section,
            OpenVR.k_pch_SteamVR_SupersampleScale_Float,
            ref err);

        if (err != EVRSettingsError.None || scale <= 0.05f)
        {
            return 100;
        }

        return Math.Clamp((int)Math.Round(scale * 100.0), 20, 500);
    }

    private bool TryConnect(out string status)
    {
        var initErr = EVRInitError.None;
        OpenVR.Init(ref initErr, EVRApplicationType.VRApplication_Background);
        if (initErr != EVRInitError.None)
        {
            status = initErr == EVRInitError.Init_NoServerForBackgroundApp
                ? "等待 SteamVR 启动..."
                : $"OpenVR 连接中: {initErr}";
            return false;
        }

        _connected = true;
        _lastFrameIndex = 0;
        _lastFrameAdvanceSec = _clock.Elapsed.TotalSeconds;
        _lastVrServerCheckSec = _lastFrameAdvanceSec;
        _lastNumLoading = 0;
        _smoothedFps = 0;
        status = "已连接 SteamVR";
        Connected?.Invoke();
        return true;
    }

    private static bool IsVrServerProcessRunning()
    {
        var procs = Process.GetProcessesByName("vrserver");
        try
        {
            return procs.Length > 0;
        }
        finally
        {
            foreach (var p in procs)
            {
                p.Dispose();
            }
        }
    }

    private void Disconnect()
    {
        if (!_connected) return;
        _connected = false;
        try
        {
            OpenVR.Shutdown();
        }
        catch
        {
            // Ignore shutdown exception if vrserver already terminated.
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Disconnect();
    }
}
