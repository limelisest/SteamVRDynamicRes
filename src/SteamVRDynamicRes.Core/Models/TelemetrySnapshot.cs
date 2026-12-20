namespace SteamVRDynamicRes.Core.Models;

public enum ControllerState
{
    Disconnected,
    Paused,
    WaitingForApp,
    Idle,
    ScalingDown,
    Cooldown,
    ScalingUp,
    CircuitBreakerTripped
}

public sealed record GpuMetrics(
    bool Available,
    string GpuName,
    string SourceName,
    double GpuUtilizationPercent,
    double MemoryControllerUtilizationPercent,
    double VramUsedMb,
    double VramTotalMb,
    int GraphicsClockMhz,
    int MaxGraphicsClockMhz,
    double PowerDrawWatts,
    double PowerLimitWatts)
{
    public double VramUsagePercent => VramTotalMb > 0 ? Math.Clamp(VramUsedMb / VramTotalMb * 100.0, 0, 100) : 0;

    public double ClockRatio => MaxGraphicsClockMhz > 0 ? (double)GraphicsClockMhz / MaxGraphicsClockMhz : 1.0;

    public double PowerRatio => PowerLimitWatts > 0 ? PowerDrawWatts / PowerLimitWatts : 1.0;

    public bool IsLikelyPowerSavingLowClock =>
        MaxGraphicsClockMhz > 0 &&
        ClockRatio < 0.45 &&
        (PowerLimitWatts <= 0 || PowerRatio < 0.35);

    public static GpuMetrics Unavailable(string reason) =>
        new(false, reason, "None", 0, 0, 0, 0, 0, 0, 0, 0);
}

public sealed record SteamVrFrameSnapshot(
    bool Connected,
    string StatusText,
    float RefreshRateHz,
    double AppFps,
    float GpuFrameTimeMs,
    float CpuFrameTimeMs,
    bool IsReprojecting,
    bool IsLoadingScene,
    uint SceneProcessId,
    string SceneAppKey,
    int CurrentResolutionPercent,
    uint RenderWidth = 0,
    uint RenderHeight = 0)
{
    public bool HasSceneApp => SceneProcessId != 0;

    public bool HasRenderSize => Connected && RenderWidth > 0 && RenderHeight > 0;

    /// <summary>
    /// Computes single-eye render target dimensions for a given supersample percentage.
    /// OpenVR GetRecommendedRenderTargetSize already includes the current supersampleScale (pixel area factor),
    /// so dimensions scale by sqrt(targetPercent / currentPercent).
    /// </summary>
    public (int Width, int Height)? EstimateResolutionForPercent(int targetPercent)
    {
        if (!HasRenderSize || CurrentResolutionPercent <= 0 || targetPercent <= 0)
        {
            return null;
        }

        if (targetPercent == CurrentResolutionPercent)
        {
            return ((int)RenderWidth, (int)RenderHeight);
        }

        var linearRatio = Math.Sqrt((double)targetPercent / CurrentResolutionPercent);
        var w = Math.Max(64, ((int)Math.Round(RenderWidth * linearRatio) + 1) & ~1);
        var h = Math.Max(64, ((int)Math.Round(RenderHeight * linearRatio) + 1) & ~1);
        return (w, h);
    }

    public static SteamVrFrameSnapshot Disconnected(string status = "等待 SteamVR") =>
        new(false, status, 0, 0, 0, 0, false, false, 0, string.Empty, 100, 0, 0);
}

public sealed record ControllerDecision(
    ControllerState State,
    int? TargetResolutionPercent,
    string Reason,
    bool IsResolutionChanged,
    double SmoothedGpuPercent,
    double HoldProgressSeconds);

public sealed record TelemetrySnapshot(
    DateTimeOffset Timestamp,
    GpuMetrics Gpu,
    SteamVrFrameSnapshot SteamVr,
    ControllerState State,
    double SmoothedGpuPercent,
    int CurrentResolutionPercent,
    int? OriginalResolutionPercent,
    string StatusReason,
    string? LastActionMessage);
