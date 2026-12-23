using System.Text.Json;
using SteamVRDynamicRes.Core.Localization;
using SteamVRDynamicRes.Core.Monitoring;

namespace SteamVRDynamicRes.Core.Models;

public sealed class DynamicResConfig
{
    public bool Enabled { get; set; } = true;

    /// <summary>界面语言：Auto / En / ZhCn / Ja</summary>
    public AppLanguage Language { get; set; } = AppLanguage.Auto;

    /// <summary>界面模式：false = 简化模式，true = 高级模式</summary>
    public bool IsAdvancedMode { get; set; } = false;

    /// <summary>最低分辨率下限（%），默认 50%</summary>
    public int MinResolutionPercent { get; set; } = 50;

    /// <summary>最高分辨率上限（%），默认 100%</summary>
    public int MaxResolutionPercent { get; set; } = 100;

    /// <summary>触发降档的 GPU 3D 占用率阈值（%），默认 90%</summary>
    public double ScaleDownTriggerGpuPercent { get; set; } = 90.0;

    /// <summary>停止降档的 GPU 3D 占用率阈值（%），默认 80%</summary>
    public double ScaleDownStopGpuPercent { get; set; } = 80.0;

    /// <summary>允许开始回升分辨率的 GPU 3D 占用率阈值（%），默认 65%</summary>
    public double ScaleUpTriggerGpuPercent { get; set; } = 65.0;

    /// <summary>回升过程中触及此 GPU 占用率即停止回升（%），默认 78%</summary>
    public double ScaleUpStopGpuPercent { get; set; } = 78.0;

    /// <summary>目标满意帧率（FPS）；达到此帧率则停止降档。设为 0 表示忽略帧率仅看 GPU 占用。</summary>
    public double TargetFps { get; set; } = 60.0;

    /// <summary>GPU 持续高于触发阈值多少秒后启动降档，默认 3 秒</summary>
    public double ScaleDownHoldSeconds { get; set; } = 3.0;

    /// <summary>GPU 持续低于回升阈值多少秒后启动回升，默认 8 秒</summary>
    public double ScaleUpHoldSeconds { get; set; } = 8.0;

    /// <summary>重度满载（GPU >= 97%）时每次降档步长（%），默认 8%</summary>
    public int HeavyLoadStepDownPercent { get; set; } = 8;

    /// <summary>轻度超载（Trigger <= GPU < 97%）时每次降档步长（%），默认 4%</summary>
    public int LightLoadStepDownPercent { get; set; } = 4;

    /// <summary>每次回升步长（%），默认 5%</summary>
    public int StepUpPercent { get; set; } = 5;

    /// <summary>每次调整分辨率后的等待冷却秒数，默认 2 秒</summary>
    public double CooldownSeconds { get; set; } = 2.0;

    /// <summary>连续回升时每步间隔秒数，默认 5 秒</summary>
    public double ScaleUpIntervalSeconds { get; set; } = 5.0;

    /// <summary>GPU 占用率滑动平均窗口（秒），默认 2.5 秒</summary>
    public double SampleWindowSeconds { get; set; } = 2.5;

    /// <summary>防止显卡节能降频导致“低频虚高占用”误降分辨率</summary>
    public bool EnableLowClockGuard { get; set; } = true;

    /// <summary>开启无效降档熔断（连续降 2 档后 GPU 帧时间和帧率几乎无改善则暂停继续降，防止爆显存/CPU 瓶颈白糊）</summary>
    public bool EnableStallCircuitBreaker { get; set; } = true;

    /// <summary>检测到切图 / Loading 过场后自动快速恢复到最高分辨率</summary>
    public bool EnableSceneLoadingReset { get; set; } = true;

    /// <summary>退出程序时自动恢复 SteamVR 原始分辨率设置</summary>
    public bool RestoreOriginalOnExit { get; set; } = true;

    /// <summary>仅在有 VR 游戏（Scene App）运行时才自动调节</summary>
    public bool OnlyWhenSceneAppRunning { get; set; } = true;

    /// <summary>可选应用名关键词过滤（留空=所有游戏，例如填 vrchat 或 438100 仅对 VRChat 生效）</summary>
    public string TargetAppFilter { get; set; } = string.Empty;

    /// <summary>GPU 监控后端模式：Auto / Nvml / AmdAdlx / WindowsGeneric</summary>
    public GpuMonitorMode GpuMonitorMode { get; set; } = GpuMonitorMode.Auto;

    /// <summary>已选显卡的 DXGI LUID 标识（留空默认选主独显）</summary>
    public string SelectedGpuLuid { get; set; } = string.Empty;

    /// <summary>显卡索引（兼容回退）</summary>
    public int GpuIndex { get; set; } = 0;

    /// <summary>随 SteamVR 启动时自动隐藏到系统托盘</summary>
    public bool StartMinimizedWithSteamVr { get; set; } = true;

    /// <summary>SteamVR 退出时自动关闭本工具（默认开启，避免残留进程影响下次随 SteamVR 启动）</summary>
    public bool ExitWithSteamVr { get; set; } = true;

    public DynamicResConfig Clone() => (DynamicResConfig)MemberwiseClone();

    public void Sanitize()
    {
        MinResolutionPercent = Math.Clamp(MinResolutionPercent, 20, 200);
        MaxResolutionPercent = Math.Clamp(MaxResolutionPercent, 20, 300);
        if (MaxResolutionPercent < MinResolutionPercent)
        {
            MaxResolutionPercent = MinResolutionPercent;
        }

        ScaleDownTriggerGpuPercent = Math.Clamp(ScaleDownTriggerGpuPercent, 50, 100);
        ScaleDownStopGpuPercent = Math.Clamp(ScaleDownStopGpuPercent, 30, ScaleDownTriggerGpuPercent - 1);
        ScaleUpStopGpuPercent = Math.Clamp(ScaleUpStopGpuPercent, 25, ScaleDownStopGpuPercent);
        ScaleUpTriggerGpuPercent = Math.Clamp(ScaleUpTriggerGpuPercent, 10, ScaleUpStopGpuPercent - 1);

        TargetFps = Math.Clamp(TargetFps, 0, 240);
        ScaleDownHoldSeconds = Math.Clamp(ScaleDownHoldSeconds, 0.5, 30.0);
        ScaleUpHoldSeconds = Math.Clamp(ScaleUpHoldSeconds, 1.0, 60.0);
        HeavyLoadStepDownPercent = Math.Clamp(HeavyLoadStepDownPercent, 1, 30);
        LightLoadStepDownPercent = Math.Clamp(LightLoadStepDownPercent, 1, HeavyLoadStepDownPercent);
        StepUpPercent = Math.Clamp(StepUpPercent, 1, 25);
        CooldownSeconds = Math.Clamp(CooldownSeconds, 0.5, 15.0);
        ScaleUpIntervalSeconds = Math.Clamp(ScaleUpIntervalSeconds, 1.0, 30.0);
        SampleWindowSeconds = Math.Clamp(SampleWindowSeconds, 0.5, 10.0);
        GpuIndex = Math.Max(0, GpuIndex);
        TargetAppFilter = (TargetAppFilter ?? string.Empty).Trim();
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static string DefaultConfigPath =>
        Path.Combine(AppContext.BaseDirectory, "config.json");

    public static DynamicResConfig Load(string? path = null)
    {
        var file = path ?? DefaultConfigPath;
        try
        {
            if (File.Exists(file))
            {
                var json = File.ReadAllText(file);
                var cfg = JsonSerializer.Deserialize<DynamicResConfig>(json, JsonOptions);
                if (cfg != null)
                {
                    cfg.Sanitize();
                    return cfg;
                }
            }
        }
        catch
        {
            // Ignore malformed config and fall back to defaults.
        }

        var fallback = new DynamicResConfig();
        fallback.Sanitize();
        return fallback;
    }

    public void Save(string? path = null)
    {
        Sanitize();
        var file = path ?? DefaultConfigPath;
        var dir = Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(this, JsonOptions);
        File.WriteAllText(file, json);
    }
}
