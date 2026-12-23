using SteamVRDynamicRes.Core.Engine;
using SteamVRDynamicRes.Core.Models;
using SteamVRDynamicRes.Core.Monitoring;
using SteamVRDynamicRes.Core.OpenVr;

var passed = 0;
var failed = 0;

void RunTest(string name, Action test)
{
    try
    {
        test();
        Console.WriteLine($"[PASS] {name}");
        passed++;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[FAIL] {name}: {ex.Message}");
        failed++;
    }
}

void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static GpuMetrics MakeGpu(double util, int clockMhz = 2600, int maxClockMhz = 3090, double powerW = 140, double powerLimitW = 180) =>
    new(true, "NVIDIA GeForce RTX 5060 Ti", "NVML", util, 40, 8192, 16311, clockMhz, maxClockMhz, powerW, powerLimitW);

static SteamVrFrameSnapshot MakeVr(int resPercent, double fps = 45, float gpuMs = 18f, float cpuMs = 10f, bool isLoading = false, string appKey = "steam.app.438100") =>
    new(true, "已连接 SteamVR", 90f, fps, gpuMs, cpuMs, fps < 85, isLoading, 12345, appKey, resPercent);

// 1. 90% 触发降档 -> 持续降到 <=80% 停止 -> 回到 86% 不降 -> 再次持续 >=90% 才继续降
RunTest("Hysteresis: >=90% triggers, keeps stepping down until <=80%, re-triggers only >=90%", () =>
{
    var ctrl = new DynamicResolutionController();
    var cfg = new DynamicResConfig
    {
        ScaleDownTriggerGpuPercent = 90,
        ScaleDownStopGpuPercent = 80,
        ScaleDownHoldSeconds = 3.0,
        CooldownSeconds = 2.0,
        LightLoadStepDownPercent = 4,
        HeavyLoadStepDownPercent = 8,
        TargetFps = 60,
        SampleWindowSeconds = 1.0
    };

    var res = 100;
    ControllerDecision last = default!;

    // Hold 94% for 3.0 seconds -> triggers first step down (100 -> 96)
    for (double t = 0; t <= 3.0; t += 0.5)
    {
        last = ctrl.Step(t, cfg, MakeGpu(94), MakeVr(res, fps: 45, gpuMs: 18f));
        if (last.IsResolutionChanged) res = last.TargetResolutionPercent!.Value;
    }
    Assert(res == 96, $"Expected first step down to 96%, got {res}%");
    Assert(last.State == ControllerState.ScalingDown, $"Expected ScalingDown, got {last.State}");

    // During 2.0s cooldown -> no change
    for (double t = 3.5; t < 5.0; t += 0.5)
    {
        last = ctrl.Step(t, cfg, MakeGpu(86), MakeVr(res, fps: 48, gpuMs: 16f));
        Assert(!last.IsResolutionChanged, $"Should not change during cooldown at t={t}");
    }

    // After cooldown, GPU is 86% (still > 80% stop line!) -> should continue stepping down without needing >=90%!
    last = ctrl.Step(5.5, cfg, MakeGpu(86), MakeVr(res, fps: 48, gpuMs: 16f));
    Assert(last.IsResolutionChanged && last.TargetResolutionPercent == 92,
        $"Expected continued step down to 92% while GPU=86% (>80%), got changed={last.IsResolutionChanged}, target={last.TargetResolutionPercent}");
    res = last.TargetResolutionPercent!.Value;

    // Cooldown ends and GPU drops to 79% (<=80%) -> stops scaling down and returns to Idle
    for (double t = 6.0; t <= 8.0; t += 0.5)
    {
        last = ctrl.Step(t, cfg, MakeGpu(79), MakeVr(res, fps: 55, gpuMs: 14f));
    }
    Assert(last.State == ControllerState.Idle, $"Expected Idle once GPU<=80%, got {last.State}");
    Assert(res == 92, $"Expected res stayed 92%, got {res}%");

    // GPU rises to 86% (<90% trigger) for 5 seconds -> must NOT scale down!
    for (double t = 8.5; t <= 13.5; t += 0.5)
    {
        last = ctrl.Step(t, cfg, MakeGpu(86), MakeVr(res, fps: 52, gpuMs: 15f));
        Assert(!last.IsResolutionChanged, $"Must NOT re-trigger at 86% (<90%) at t={t}");
    }

    // GPU rises to 98% (>=97% heavy load) for 3.5 seconds -> re-triggers with heavy step (-8%: 92 -> 84)
    for (double t = 14.0; t <= 18.0; t += 0.5)
    {
        last = ctrl.Step(t, cfg, MakeGpu(98), MakeVr(res, fps: 40, gpuMs: 22f));
        if (last.IsResolutionChanged)
        {
            res = last.TargetResolutionPercent!.Value;
            break;
        }
    }
    Assert(res == 84, $"Expected heavy step down 92% -> 84%, got {res}%");
});

// 2. FPS 达到目标（60 FPS）时，即使 GPU 95% 也不降分辨率
RunTest("Target FPS satisfied prevents unnecessary downscaling", () =>
{
    var ctrl = new DynamicResolutionController();
    var cfg = new DynamicResConfig { TargetFps = 60, ScaleDownTriggerGpuPercent = 90, ScaleDownHoldSeconds = 2.0 };

    for (double t = 0; t <= 10.0; t += 0.5)
    {
        var d = ctrl.Step(t, cfg, MakeGpu(95), MakeVr(100, fps: 65, gpuMs: 14f));
        Assert(!d.IsResolutionChanged, $"Should not scale down when FPS (65) >= target (60), t={t}");
    }
});

// 3. 显卡低频节能防误判保护
RunTest("Low-clock power saving guard prevents false downscaling", () =>
{
    var ctrl = new DynamicResolutionController();
    var cfg = new DynamicResConfig { EnableLowClockGuard = true, TargetFps = 60, ScaleDownHoldSeconds = 2.0 };

    // 900 MHz / 3090 MHz (29%), 35W / 180W (19%), GPU frametime 8ms (< 11.1ms budget)
    for (double t = 0; t <= 8.0; t += 0.5)
    {
        var d = ctrl.Step(t, cfg, MakeGpu(95, clockMhz: 900, maxClockMhz: 3090, powerW: 35, powerLimitW: 180), MakeVr(100, fps: 45, gpuMs: 8f));
        Assert(!d.IsResolutionChanged, $"Low-clock guard should prevent downscaling at t={t}");
    }
});

// 4. 过冲试探 + 无帧数收益自动回弹画质，且 15 秒后自动恢复重探（绝不永久卡死）
RunTest("Overshoot probe rolls back to sharper baseline when no FPS/GPU-time gain and recovers after timeout", () =>
{
    var ctrl = new DynamicResolutionController();
    var cfg = new DynamicResConfig
    {
        EnableStallCircuitBreaker = true,
        ScaleDownHoldSeconds = 2.0,
        CooldownSeconds = 1.5,
        LightLoadStepDownPercent = 5,
        HeavyLoadStepDownPercent = 5,
        SampleWindowSeconds = 1.0
    };

    var res = 100;
    ControllerDecision last = default!;
    double rollbackTime = -1;
    for (double t = 0; t <= 15.0; t += 0.5)
    {
        // Simulate CPU/VRAM ceiling: FPS stuck at 40, GPU frametime stuck at 22ms despite resolution dropping 100 -> 95 -> 90
        last = ctrl.Step(t, cfg, MakeGpu(95), MakeVr(res, fps: 40, gpuMs: 22f));
        if (last.IsResolutionChanged)
        {
            res = last.TargetResolutionPercent!.Value;
            if (last.State == ControllerState.CircuitBreakerTripped)
            {
                rollbackTime = t;
                break;
            }
        }
    }

    Assert(rollbackTime >= 0, "Expected overshoot rollback to trigger after 2 fruitless probe steps");
    Assert(res == 100, $"Expected rollback to restore sharper baseline 100%, got {res}%");

    // Advance past cooldown + 15s guard timeout -> should automatically recover to Idle (never stuck forever!)
    for (double t = rollbackTime + 0.5; t <= rollbackTime + 18.0; t += 0.5)
    {
        last = ctrl.Step(t, cfg, MakeGpu(95), MakeVr(res, fps: 40, gpuMs: 22f));
        if (last.State == ControllerState.Idle) break;
    }
    Assert(last.State == ControllerState.Idle, $"Expected auto-recovery to Idle after 15s guard timeout, got {last.State}");
});

// 4b. 重载持续降档时，即使 GPU 占用一直 97%，只要 FPS 在涨就绝不回弹、继续降到位
RunTest("Sustained high GPU occupancy keeps scaling down when FPS is climbing", () =>
{
    var ctrl = new DynamicResolutionController();
    var cfg = new DynamicResConfig
    {
        EnableStallCircuitBreaker = true,
        ScaleDownHoldSeconds = 2.0,
        CooldownSeconds = 1.5,
        HeavyLoadStepDownPercent = 8,
        LightLoadStepDownPercent = 8,
        MinResolutionPercent = 50,
        TargetFps = 60,
        SampleWindowSeconds = 1.0
    };

    var res = 100;
    for (double t = 0; t <= 15.0; t += 0.5)
    {
        // GPU stays saturated at 97%, but each 8% drop adds +5 FPS (real GPU bottleneck!)
        var fps = 36 + (100 - res) * 0.7;
        var gpuMs = Math.Max(10f, 24f - (100 - res) * 0.25f);
        var d = ctrl.Step(t, cfg, MakeGpu(97), MakeVr(res, fps: fps, gpuMs: gpuMs));
        if (d.IsResolutionChanged) res = d.TargetResolutionPercent!.Value;
        Assert(d.State != ControllerState.CircuitBreakerTripped, $"Must NOT falsely roll back while FPS is climbing (t={t}, res={res}%, fps={fps:0.0})");
    }

    Assert(res <= 68, $"Expected resolution to keep stepping down toward target FPS, ended at {res}%");
});

// 5. 平滑回升（GPU <= 65% 持续 8 秒开始升，> 78% 停升）
RunTest("Smooth scale-up when GPU <= 65% held and stops when GPU > 78%", () =>
{
    var ctrl = new DynamicResolutionController();
    var cfg = new DynamicResConfig
    {
        MinResolutionPercent = 50,
        MaxResolutionPercent = 100,
        ScaleUpTriggerGpuPercent = 65,
        ScaleUpStopGpuPercent = 78,
        ScaleUpHoldSeconds = 4.0,
        ScaleUpIntervalSeconds = 3.0,
        CooldownSeconds = 1.0,
        StepUpPercent = 5,
        SampleWindowSeconds = 1.0
    };

    var res = 70;
    ControllerDecision last = default!;

    for (double t = 0; t <= 5.0; t += 0.5)
    {
        last = ctrl.Step(t, cfg, MakeGpu(55), MakeVr(res, fps: 90, gpuMs: 7f));
        if (last.IsResolutionChanged) res = last.TargetResolutionPercent!.Value;
    }
    Assert(res == 75, $"Expected first scale-up 70% -> 75%, got {res}%");

    // Continue low load -> should climb to 80%
    for (double t = 5.5; t <= 9.0; t += 0.5)
    {
        last = ctrl.Step(t, cfg, MakeGpu(60), MakeVr(res, fps: 90, gpuMs: 8f));
        if (last.IsResolutionChanged) res = last.TargetResolutionPercent!.Value;
    }
    Assert(res == 80, $"Expected second scale-up 75% -> 80%, got {res}%");

    // GPU rises to 80% (>78% stop-up line) -> exits ScalingUp back to Idle
    for (double t = 9.5; t <= 12.0; t += 0.5)
    {
        last = ctrl.Step(t, cfg, MakeGpu(80), MakeVr(res, fps: 75, gpuMs: 11f));
        Assert(!last.IsResolutionChanged, $"Should stop scaling up when GPU=80% (>78%) at t={t}");
    }
    Assert(last.State == ControllerState.Idle, $"Expected Idle after stopping scale-up, got {last.State}");
});

// 6. 切图 / Loading 过场自动恢复满分辨率
RunTest("Scene loading transition resets resolution back to MaxResolutionPercent", () =>
{
    var ctrl = new DynamicResolutionController();
    var cfg = new DynamicResConfig { MaxResolutionPercent = 100, EnableSceneLoadingReset = true };

    var d1 = ctrl.Step(0.0, cfg, MakeGpu(50), MakeVr(65, isLoading: true));
    Assert(!d1.IsResolutionChanged, "Should not change while still loading");

    var d2 = ctrl.Step(1.0, cfg, MakeGpu(50), MakeVr(65, isLoading: false));
    Assert(d2.IsResolutionChanged && d2.TargetResolutionPercent == 100,
        $"Expected reset to 100% after loading finishes, got changed={d2.IsResolutionChanged}, target={d2.TargetResolutionPercent}");
});

// 7. RestoreBackupStore 持久化测试
RunTest("RestoreBackupStore saves, loads, and clears backup cleanly", () =>
{
    var tempFile = Path.Combine(Path.GetTempPath(), $"steamvr-dynres-test-{Guid.NewGuid():N}.json");
    try
    {
        var store = new RestoreBackupStore(tempFile);
        Assert(store.Load() == null, "Initial load should be null");

        var backup = new SteamVrResolutionBackup(true, false, true, 1.24f, DateTimeOffset.UtcNow);
        store.Save(backup);

        var loaded = store.Load();
        Assert(loaded != null && Math.Abs(loaded.OriginalSupersampleScale - 1.24f) < 0.001f && !loaded.OriginalManualOverride,
            "Loaded backup mismatch");

        store.Clear();
        Assert(store.Load() == null, "After Clear(), Load() should be null");
    }
    finally
    {
        if (File.Exists(tempFile)) File.Delete(tempFile);
    }
});

// 8. 本机真实 RTX 5060 Ti NVML 采样验证
RunTest("Live NVML monitor samples local RTX 5060 Ti metrics", () =>
{
    using var monitor = new NvmlGpuMonitor();
    var m = monitor.Sample(0);
    Console.WriteLine($"       -> NVML: {m.GpuName} | 3D={m.GpuUtilizationPercent:0}% | VRAM={m.VramUsedMb:0}/{m.VramTotalMb:0} MB | Clock={m.GraphicsClockMhz}/{m.MaxGraphicsClockMhz} MHz | Power={m.PowerDrawWatts:0.0}/{m.PowerLimitWatts:0.0} W");
    Assert(m.Available, $"NVML should be available on this machine, got: {m.GpuName}");
    Assert(m.VramTotalMb > 1000, "VRAM total should be > 1000 MB");
    Assert(m.MaxGraphicsClockMhz > 500, "Max graphics clock should be > 500 MHz");
});

// 9. DXGI 硬件显卡枚举验证（通用 N/A/I 卡）
RunTest("DXGI adapter enumeration lists discrete GPU first with LUID", () =>
{
    var adapters = DxgiAdapterEnumerator.EnumerateHardwareAdapters();
    Assert(adapters.Count >= 1, "Expected at least 1 hardware GPU adapter via DXGI");
    foreach (var a in adapters)
    {
        Console.WriteLine($"       -> DXGI[{a.Index}]: {a.Name} ({a.VendorName}) | {a.LuidToken} | VRAM={a.DedicatedVramTotalMb:0} MB");
    }
    Assert(adapters[0].DedicatedVramTotalMb > 1000, "Primary adapter should have >1000 MB dedicated VRAM");
});

// 10. Windows 通用模式（PDH 3D 引擎 + DXGI）采样验证
RunTest("Live Universal Windows PDH monitor samples GPU 3D and VRAM without NVML", () =>
{
    using var monitor = new WindowsPdhGpuMonitor();
    _ = monitor.Sample(0);
    Thread.Sleep(550);
    var m = monitor.Sample(0);
    Console.WriteLine($"       -> PDH:  {m.GpuName} | Source={m.SourceName} | 3D={m.GpuUtilizationPercent:0.0}% | VRAM={m.VramUsedMb:0}/{m.VramTotalMb:0} MB");
    Assert(m.Available, $"Windows PDH monitor should be available, got: {m.GpuName}");
    Assert(m.SourceName == "通用(PDH)", $"Unexpected source name: {m.SourceName}");
    Assert(m.GpuUtilizationPercent >= 0 && m.GpuUtilizationPercent <= 100, "3D utilization out of 0..100 range");
    Assert(m.VramTotalMb > 1000, "Expected DXGI total VRAM > 1000 MB");
});

// 11. 单眼像素分辨率面积缩放换算验证（未连接返回 null，连接后按 sqrt(target/current) 精确推算）
RunTest("Render pixel estimation scales by sqrt(area) when connected and hides when disconnected", () =>
{
    var disconnected = SteamVrFrameSnapshot.Disconnected();
    Assert(disconnected.EstimateResolutionForPercent(30) == null, "Disconnected should not show pixel resolution");

    var connectedAt100 = new SteamVrFrameSnapshot(true, "已连接", 90f, 90, 8f, 4f, false, false, 1, "steam.app.438100", 100, 3428, 3428);
    var at30 = connectedAt100.EstimateResolutionForPercent(30);
    Assert(at30 is (int w30, int h30) && Math.Abs(w30 - 1878) <= 4 && w30 == h30,
        $"Expected ~1878*1878 at 30% of 3428*3428, got {at30}");

    var connectedAt30 = new SteamVrFrameSnapshot(true, "已连接", 90f, 90, 8f, 4f, false, false, 1, "steam.app.438100", 30, 1880, 1880);
    var exact30 = connectedAt30.EstimateResolutionForPercent(30);
    Assert(exact30 == (1880, 1880), $"Expected exact 1880*1880 when target==current, got {exact30}");
});

// 12. AMD ADLX 原生驱动库实机采集验证（本机 9800X3D 内置 AMD Radeon GPU）
RunTest("Live AMD ADLX monitor samples local AMD GPU via amdadlx64.dll", () =>
{
    using var monitor = new AdlxGpuMonitor();
    var m = monitor.Sample(0);
    Console.WriteLine($"       -> ADLX: {m.GpuName} | Source={m.SourceName} | 3D={m.GpuUtilizationPercent:0.0}% | VRAM={m.VramUsedMb:0}/{m.VramTotalMb:0} MB | Clock={m.GraphicsClockMhz} MHz | Power={m.PowerDrawWatts:0.0} W");
    Assert(m.Available, $"ADLX should succeed on this machine with amdadlx64.dll, got: {m.GpuName}");
    Assert(m.SourceName == "AMD ADLX", $"Expected source 'AMD ADLX', got '{m.SourceName}'");
});

// 13. SteamVR 自动启动 manifest 生成与移动目录路径格式校验
RunTest("SteamVrAutoLaunchManager generates valid movable vrmanifest JSON", () =>
{
    var tempDir = Path.Combine(Path.GetTempPath(), $"svr-dynres-manifest-{Guid.NewGuid():N}");
    try
    {
        var manifestPath = Path.Combine(tempDir, SteamVrAutoLaunchManager.ManifestFileName);
        var exePath = Path.Combine(tempDir, "SteamVRDynamicRes.exe");
        SteamVrAutoLaunchManager.WriteManifestFile(manifestPath, exePath, startMinimized: true);

        Assert(File.Exists(manifestPath), "Manifest file should be written");
        var text = File.ReadAllText(manifestPath);
        Assert(text.Contains(SteamVrAutoLaunchManager.ApplicationKey, StringComparison.Ordinal), "Missing app_key");
        Assert(text.Contains("\"is_dashboard_overlay\": true", StringComparison.Ordinal), "Must set is_dashboard_overlay=true for SteamVR auto-launch");
        Assert(text.Contains("--minimized", StringComparison.Ordinal), "Missing --minimized argument");
        Assert(text.Contains("SteamVRDynamicRes.exe", StringComparison.Ordinal), "Missing executable path");
    }
    finally
    {
        if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
    }
});

// 15. SteamVR 退出时先还原原始分辨率再触发应用自动关闭（且 ExitWithSteamVr 默认开启）
RunTest("SteamVR quit restores original resolution before triggering automatic app exit", () =>
{
    var cfg = new DynamicResConfig();
    Assert(cfg.ExitWithSteamVr, "ExitWithSteamVr must default to true");

    var events = new List<string>();
    using var fakeGpu = new FakeGpuMonitor();
    using var fakeVr = new FakeSteamVrClient(() => events.Add("restore"));
    using var svc = new DynamicResolutionService(cfg, fakeGpu, fakeVr);
    svc.ExitRequested += () => events.Add("exit");

    fakeVr.SimulateSteamVrQuit();

    Assert(events.Count == 2 && events[0] == "restore" && events[1] == "exit",
        $"Expected [restore, exit], got [{string.Join(", ", events)}]");
});

Console.WriteLine();
Console.WriteLine($"Summary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;

sealed class FakeGpuMonitor : IGpuMonitor
{
    public GpuMetrics Sample(int gpuIndex = 0) => GpuMetrics.Unavailable("fake");
    public void Dispose() { }
}

sealed class FakeSteamVrClient(Action onRestore) : ISteamVrClient
{
    public bool IsConnected { get; private set; } = true;
    public int? OriginalResolutionPercent => 100;

    public event Action? Connected;
    public event Action? SteamVrQuitPending;
    public event Action? SteamVrQuitRequested;

    public void SimulateSteamVrQuit()
    {
        SteamVrQuitPending?.Invoke();
        IsConnected = false;
        SteamVrQuitRequested?.Invoke();
    }

    public SteamVrFrameSnapshot Poll() => SteamVrFrameSnapshot.Disconnected();
    public bool TrySetResolutionPercent(int percent, out string error) { error = ""; return true; }
    public bool TryRestoreOriginalResolution(out string statusMessage) { onRestore(); statusMessage = "ok"; return true; }
    public bool TryGetAutoLaunch(out bool enabled) { enabled = false; return true; }
    public bool TrySyncAutoLaunch(bool? desiredAutoLaunch, bool startMinimized, out bool resultingAutoLaunch, out string status)
    {
        resultingAutoLaunch = desiredAutoLaunch ?? false;
        status = "ok";
        return true;
    }
    public void Dispose() { _ = Connected; }
}
