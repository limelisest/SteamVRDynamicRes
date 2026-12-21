using SteamVRDynamicRes.Core.Models;

namespace SteamVRDynamicRes.Core.Engine;

/// <summary>
/// Four-state hysteresis controller with overshoot probing &amp; automatic rollback:
/// - Scales down when GPU occupancy stays high and FPS is below target.
/// - While scaling down, tracks a probe baseline (res, fps, gpuFrameMs). If stepping down
///   genuinely increases FPS or reduces GPU frame time (even while GPU occupancy remains ~95%),
///   it keeps going smoothly without false stalls.
/// - If 2 probe steps yield neither FPS gain nor GPU frame-time reduction (CPU/VRAM ceiling),
///   it rolls back to the sharper baseline resolution instead of staying blurry, and re-enables
///   probing after a short 15s timeout (or immediately if FPS drops further or scene reloads).
/// </summary>
public sealed class DynamicResolutionController
{
    private const double ProbeRollbackTimeoutSec = 15.0;
    private const int ProbeStepsBeforeEvaluate = 2;

    private readonly Queue<(double TimeSec, double GpuUtil)> _gpuSamples = new();

    private ControllerState _state = ControllerState.Idle;
    private ControllerState _stateAfterCooldown = ControllerState.Idle;

    private double _cooldownEndSec;
    private double _highLoadSinceSec = -1;
    private double _lowLoadSinceSec = -1;
    private double _lastScaleUpSec = -1;

    private bool _wasLoadingScene;
    private int _lastAppliedResolutionPercent;

    // Overshoot probe & rollback tracking
    private bool _probeActive;
    private int _probeBaselineRes;
    private double _probeBaselineFps;
    private float _probeBaselineGpuMs;
    private int _probeStepsTaken;
    private double _rollbackGuardUntilSec;
    private double _rollbackGuardFps;

    public ControllerState CurrentState => _state;

    public void Reset()
    {
        _gpuSamples.Clear();
        _state = ControllerState.Idle;
        _stateAfterCooldown = ControllerState.Idle;
        _cooldownEndSec = 0;
        _highLoadSinceSec = -1;
        _lowLoadSinceSec = -1;
        _lastScaleUpSec = -1;
        _wasLoadingScene = false;
        _lastAppliedResolutionPercent = 0;
        ClearProbe();
        _rollbackGuardUntilSec = 0;
        _rollbackGuardFps = 0;
    }

    /// <summary>
    /// Call when the user manually overrides the resolution so timers and probe state reset cleanly.
    /// </summary>
    public void NotifyManualOverride(int newResolutionPercent, double nowSec)
    {
        _lastAppliedResolutionPercent = newResolutionPercent;
        _highLoadSinceSec = -1;
        _lowLoadSinceSec = -1;
        ClearProbe();
        _rollbackGuardUntilSec = 0;
        _state = ControllerState.Cooldown;
        _stateAfterCooldown = ControllerState.Idle;
        _cooldownEndSec = nowSec + 2.0;
        _gpuSamples.Clear();
    }

    public ControllerDecision Step(
        double nowSec,
        DynamicResConfig config,
        GpuMetrics gpu,
        SteamVrFrameSnapshot vr)
    {
        if (!vr.Connected)
        {
            Reset();
            return new ControllerDecision(ControllerState.Disconnected, null, vr.StatusText, false, gpu.GpuUtilizationPercent, 0);
        }

        if (!config.Enabled)
        {
            _highLoadSinceSec = -1;
            _lowLoadSinceSec = -1;
            ClearProbe();
            _state = ControllerState.Paused;
            return new ControllerDecision(ControllerState.Paused, null, "已暂停", false, gpu.GpuUtilizationPercent, 0);
        }

        if (!gpu.Available)
        {
            _state = ControllerState.Paused;
            return new ControllerDecision(ControllerState.Paused, null, $"GPU 不可用: {gpu.GpuName}", false, 0, 0);
        }

        if (config.OnlyWhenSceneAppRunning && !vr.HasSceneApp)
        {
            _highLoadSinceSec = -1;
            _lowLoadSinceSec = -1;
            ClearProbe();
            _state = ControllerState.WaitingForApp;
            return new ControllerDecision(ControllerState.WaitingForApp, null, "等待游戏启动", false, gpu.GpuUtilizationPercent, 0);
        }

        if (!string.IsNullOrEmpty(config.TargetAppFilter) &&
            !vr.SceneAppKey.Contains(config.TargetAppFilter, StringComparison.OrdinalIgnoreCase))
        {
            _highLoadSinceSec = -1;
            _lowLoadSinceSec = -1;
            ClearProbe();
            _state = ControllerState.WaitingForApp;
            return new ControllerDecision(
                ControllerState.WaitingForApp,
                null,
                $"跳过非目标应用 ({vr.SceneAppKey})",
                false,
                gpu.GpuUtilizationPercent,
                0);
        }

        var currentRes = vr.CurrentResolutionPercent;
        if (_lastAppliedResolutionPercent == 0)
        {
            _lastAppliedResolutionPercent = currentRes;
        }

        // Handle VRChat map / scene loading transitions.
        if (config.EnableSceneLoadingReset)
        {
            if (vr.IsLoadingScene)
            {
                _wasLoadingScene = true;
                _highLoadSinceSec = -1;
                _lowLoadSinceSec = -1;
                ClearProbe();
                _rollbackGuardUntilSec = 0;
                return new ControllerDecision(_state, null, "加载中", false, PushAndSmooth(nowSec, gpu.GpuUtilizationPercent, config.SampleWindowSeconds), 0);
            }

            if (_wasLoadingScene)
            {
                _wasLoadingScene = false;
                ClearProbe();
                _rollbackGuardUntilSec = 0;
                _gpuSamples.Clear();
                if (currentRes < config.MaxResolutionPercent)
                {
                    var resetRes = config.MaxResolutionPercent;
                    EnterCooldown(nowSec, config.CooldownSeconds, ControllerState.Idle, resetRes);
                    return new ControllerDecision(
                        ControllerState.Cooldown,
                        resetRes,
                        $"切图恢复 {resetRes}%",
                        true,
                        gpu.GpuUtilizationPercent,
                        0);
                }
            }
        }

        var smoothedGpu = PushAndSmooth(nowSec, gpu.GpuUtilizationPercent, config.SampleWindowSeconds);
        var fpsSatisfied = IsFpsSatisfied(config, vr);
        var lowClockGuarded = IsLowClockGuarded(config, gpu, vr);

        // Cooldown period after changing resolution so Unity finishes resizing RenderTargets.
        if (_state == ControllerState.Cooldown)
        {
            if (nowSec < _cooldownEndSec)
            {
                if (_cooldownEndSec - nowSec > 0.9)
                {
                    _gpuSamples.Clear();
                }

                var remain = Math.Max(0, _cooldownEndSec - nowSec);
                return new ControllerDecision(
                    ControllerState.Cooldown,
                    null,
                    $"冷却 {remain:0.0}s",
                    false,
                    smoothedGpu,
                    0);
            }

            // Cooldown finished -> if we finished an overshoot probe cycle, evaluate real gain.
            if (_stateAfterCooldown == ControllerState.ScalingDown &&
                config.EnableStallCircuitBreaker &&
                _probeActive &&
                _probeStepsTaken >= ProbeStepsBeforeEvaluate)
            {
                if (HasMeaningfulProbeGain(config, vr, smoothedGpu))
                {
                    // Genuine gain! Lock in current point as the new baseline and continue if still needed.
                    BeginProbe(currentRes, vr);
                }
                else if (currentRes < _probeBaselineRes)
                {
                    // Overshoot proved no FPS/GPU-frametime gain -> roll back to sharper baseline!
                    var rollbackTarget = Math.Clamp(_probeBaselineRes, config.MinResolutionPercent, config.MaxResolutionPercent);
                    ClearProbe();
                    _highLoadSinceSec = -1;
                    _rollbackGuardUntilSec = nowSec + ProbeRollbackTimeoutSec;
                    _rollbackGuardFps = vr.AppFps;
                    EnterCooldown(nowSec, config.CooldownSeconds, ControllerState.CircuitBreakerTripped, rollbackTarget);
                    return new ControllerDecision(
                        ControllerState.CircuitBreakerTripped,
                        rollbackTarget,
                        $"无帧数收益，回弹 {currentRes}% → {rollbackTarget}%",
                        true,
                        smoothedGpu,
                        0);
                }
                else
                {
                    ClearProbe();
                }
            }

            _state = _stateAfterCooldown;
        }

        // Post-rollback short guard: prevents immediately repeating a useless downward probe,
        // but releases automatically after 15s, or immediately if FPS drops noticeably or load relieves.
        if (_state == ControllerState.CircuitBreakerTripped)
        {
            var timedOut = nowSec >= _rollbackGuardUntilSec;
            var loadRelieved = smoothedGpu <= config.ScaleDownStopGpuPercent || fpsSatisfied;
            var fpsDegradedFurther = _rollbackGuardFps > 5.0 && vr.AppFps > 0.1 && (_rollbackGuardFps - vr.AppFps) >= 4.0;

            if (timedOut || loadRelieved || fpsDegradedFurther)
            {
                _state = ControllerState.Idle;
                _rollbackGuardUntilSec = 0;
                _highLoadSinceSec = -1;
                var reason = fpsDegradedFurther
                    ? "帧率继续下降，恢复探测"
                    : (loadRelieved ? "负载缓解，恢复正常" : "冷却结束，恢复正常");
                return new ControllerDecision(ControllerState.Idle, null, reason, false, smoothedGpu, 0);
            }

            var remain = Math.Max(0, _rollbackGuardUntilSec - nowSec);
            return new ControllerDecision(
                ControllerState.CircuitBreakerTripped,
                null,
                $"已回弹保画质 ({remain:0}s 后重探)",
                false,
                smoothedGpu,
                0);
        }

        // Active ScalingDown state: keep stepping down until GPU <= StopThreshold, FPS satisfied, or min cap.
        if (_state == ControllerState.ScalingDown)
        {
            if (smoothedGpu <= config.ScaleDownStopGpuPercent)
            {
                _state = ControllerState.Idle;
                _highLoadSinceSec = -1;
                ClearProbe();
                return new ControllerDecision(
                    ControllerState.Idle,
                    null,
                    $"GPU ≤ {config.ScaleDownStopGpuPercent:0}%，停止降档",
                    false,
                    smoothedGpu,
                    0);
            }

            if (fpsSatisfied)
            {
                _state = ControllerState.Idle;
                _highLoadSinceSec = -1;
                ClearProbe();
                return new ControllerDecision(
                    ControllerState.Idle,
                    null,
                    $"达到 {config.TargetFps:0} FPS，停止降档",
                    false,
                    smoothedGpu,
                    0);
            }

            if (lowClockGuarded)
            {
                _state = ControllerState.Idle;
                _highLoadSinceSec = -1;
                ClearProbe();
                return new ControllerDecision(
                    ControllerState.Idle,
                    null,
                    $"低频 ({gpu.GraphicsClockMhz} MHz)，跳过降档",
                    false,
                    smoothedGpu,
                    0);
            }

            if (currentRes <= config.MinResolutionPercent)
            {
                // Hit floor: if overshoot probe was active with zero gain, roll back right away!
                if (config.EnableStallCircuitBreaker &&
                    _probeActive &&
                    _probeStepsTaken >= 1 &&
                    currentRes < _probeBaselineRes &&
                    !HasMeaningfulProbeGain(config, vr, smoothedGpu))
                {
                    var rollbackTarget = Math.Clamp(_probeBaselineRes, config.MinResolutionPercent, config.MaxResolutionPercent);
                    ClearProbe();
                    _highLoadSinceSec = -1;
                    _rollbackGuardUntilSec = nowSec + ProbeRollbackTimeoutSec;
                    _rollbackGuardFps = vr.AppFps;
                    EnterCooldown(nowSec, config.CooldownSeconds, ControllerState.CircuitBreakerTripped, rollbackTarget);
                    return new ControllerDecision(
                        ControllerState.CircuitBreakerTripped,
                        rollbackTarget,
                        $"探底无收益，回弹 {currentRes}% → {rollbackTarget}%",
                        true,
                        smoothedGpu,
                        0);
                }

                _state = ControllerState.Idle;
                _highLoadSinceSec = -1;
                ClearProbe();
                return new ControllerDecision(
                    ControllerState.Idle,
                    null,
                    $"已达下限 {config.MinResolutionPercent}%",
                    false,
                    smoothedGpu,
                    0);
            }

            if (!_probeActive)
            {
                BeginProbe(currentRes, vr);
            }

            var stepDown = smoothedGpu >= 97.0
                ? config.HeavyLoadStepDownPercent
                : config.LightLoadStepDownPercent;
            var nextRes = Math.Max(config.MinResolutionPercent, currentRes - stepDown);

            _probeStepsTaken++;
            EnterCooldown(nowSec, config.CooldownSeconds, ControllerState.ScalingDown, nextRes);
            return new ControllerDecision(
                ControllerState.ScalingDown,
                nextRes,
                $"降档 {currentRes}% → {nextRes}%",
                true,
                smoothedGpu,
                0);
        }

        // Active ScalingUp state: restore clarity toward max resolution while headroom remains.
        if (_state == ControllerState.ScalingUp)
        {
            if (smoothedGpu > config.ScaleUpStopGpuPercent ||
                gpu.GpuUtilizationPercent > config.ScaleUpStopGpuPercent)
            {
                _state = ControllerState.Idle;
                _lowLoadSinceSec = -1;
                return new ControllerDecision(
                    ControllerState.Idle,
                    null,
                    $"GPU > {config.ScaleUpStopGpuPercent:0}%，停止回升",
                    false,
                    smoothedGpu,
                    0);
            }

            if (currentRes >= config.MaxResolutionPercent)
            {
                _state = ControllerState.Idle;
                _lowLoadSinceSec = -1;
                return new ControllerDecision(
                    ControllerState.Idle,
                    null,
                    $"已达上限 {config.MaxResolutionPercent}%",
                    false,
                    smoothedGpu,
                    0);
            }

            if (_lastScaleUpSec >= 0 && nowSec - _lastScaleUpSec < config.ScaleUpIntervalSeconds)
            {
                var remain = config.ScaleUpIntervalSeconds - (nowSec - _lastScaleUpSec);
                return new ControllerDecision(
                    ControllerState.ScalingUp,
                    null,
                    $"回升等待 {remain:0.0}s",
                    false,
                    smoothedGpu,
                    0);
            }

            var nextRes = Math.Min(config.MaxResolutionPercent, currentRes + config.StepUpPercent);
            _lastScaleUpSec = nowSec;
            EnterCooldown(nowSec, config.CooldownSeconds, ControllerState.ScalingUp, nextRes);
            return new ControllerDecision(
                ControllerState.ScalingUp,
                nextRes,
                $"回升 {currentRes}% → {nextRes}%",
                true,
                smoothedGpu,
                0);
        }

        // Idle state: monitor for sustained high load (>= Trigger) or headroom for scale-up.
        if (smoothedGpu >= config.ScaleDownTriggerGpuPercent &&
            !fpsSatisfied &&
            !lowClockGuarded &&
            currentRes > config.MinResolutionPercent)
        {
            _lowLoadSinceSec = -1;
            if (_highLoadSinceSec < 0)
            {
                _highLoadSinceSec = nowSec;
            }

            var held = nowSec - _highLoadSinceSec;
            if (held >= config.ScaleDownHoldSeconds)
            {
                var stepDown = smoothedGpu >= 97.0
                    ? config.HeavyLoadStepDownPercent
                    : config.LightLoadStepDownPercent;
                var nextRes = Math.Max(config.MinResolutionPercent, currentRes - stepDown);

                _highLoadSinceSec = -1;
                BeginProbe(currentRes, vr);
                _probeStepsTaken = 1;
                EnterCooldown(nowSec, config.CooldownSeconds, ControllerState.ScalingDown, nextRes);

                return new ControllerDecision(
                    ControllerState.ScalingDown,
                    nextRes,
                    $"降档 {currentRes}% → {nextRes}%",
                    true,
                    smoothedGpu,
                    held);
            }

            return new ControllerDecision(
                ControllerState.Idle,
                null,
                $"准备降档 {held:0.0}/{config.ScaleDownHoldSeconds:0.0}s",
                false,
                smoothedGpu,
                held);
        }

        _highLoadSinceSec = -1;

        // Scale up when GPU is clearly idle (<= ScaleUpTrigger), OR when FPS already meets target
        // and GPU still has clear headroom (<= ScaleUpStop - 3%) so extra GPU budget goes back into clarity.
        var hasScaleUpHeadroom =
            smoothedGpu <= config.ScaleUpTriggerGpuPercent ||
            (fpsSatisfied && smoothedGpu <= Math.Max(config.ScaleUpTriggerGpuPercent, config.ScaleUpStopGpuPercent - 3.0));

        if (currentRes < config.MaxResolutionPercent && hasScaleUpHeadroom)
        {
            if (_lowLoadSinceSec < 0)
            {
                _lowLoadSinceSec = nowSec;
            }

            var held = nowSec - _lowLoadSinceSec;
            if (held >= config.ScaleUpHoldSeconds)
            {
                var nextRes = Math.Min(config.MaxResolutionPercent, currentRes + config.StepUpPercent);
                _lowLoadSinceSec = -1;
                _lastScaleUpSec = nowSec;
                EnterCooldown(nowSec, config.CooldownSeconds, ControllerState.ScalingUp, nextRes);

                return new ControllerDecision(
                    ControllerState.ScalingUp,
                    nextRes,
                    $"回升 {currentRes}% → {nextRes}%",
                    true,
                    smoothedGpu,
                    held);
            }

            return new ControllerDecision(
                ControllerState.Idle,
                null,
                $"准备回升 {held:0.0}/{config.ScaleUpHoldSeconds:0.0}s",
                false,
                smoothedGpu,
                held);
        }

        _lowLoadSinceSec = -1;

        var idleReason = lowClockGuarded && smoothedGpu >= config.ScaleDownTriggerGpuPercent
            ? $"低频 ({gpu.GraphicsClockMhz} MHz)"
            : fpsSatisfied && smoothedGpu >= config.ScaleDownTriggerGpuPercent
                ? $"已达目标帧率 ({vr.AppFps:0} FPS)"
                : "正常";

        return new ControllerDecision(ControllerState.Idle, null, idleReason, false, smoothedGpu, 0);
    }

    private void BeginProbe(int baselineRes, SteamVrFrameSnapshot vr)
    {
        _probeActive = true;
        _probeBaselineRes = baselineRes;
        _probeBaselineFps = vr.AppFps;
        _probeBaselineGpuMs = vr.GpuFrameTimeMs;
        _probeStepsTaken = 0;
    }

    private void ClearProbe()
    {
        _probeActive = false;
        _probeStepsTaken = 0;
    }

    private bool HasMeaningfulProbeGain(DynamicResConfig config, SteamVrFrameSnapshot vr, double postSmoothedGpu)
    {
        // 1. GPU occupancy already relieved below stop threshold -> clearly worked!
        if (postSmoothedGpu <= config.ScaleDownStopGpuPercent)
        {
            return true;
        }

        // 2. FPS actually climbed (>= 2.5 FPS) or reached target FPS -> goal achieved!
        if (IsFpsSatisfied(config, vr))
        {
            return true;
        }

        if (_probeBaselineFps > 0.1 && vr.AppFps - _probeBaselineFps >= 2.5)
        {
            return true;
        }

        // 3. Even if reprojection locks FPS to half-refresh, a real >= 6% drop in GPU frame time
        //    means downscaling IS relieving the GPU and getting closer to breaking out of reprojection.
        if (_probeBaselineGpuMs > 0.5f && vr.GpuFrameTimeMs > 0.5f)
        {
            var relDrop = (_probeBaselineGpuMs - vr.GpuFrameTimeMs) / _probeBaselineGpuMs;
            if (relDrop >= 0.06f)
            {
                return true;
            }
        }

        return false;
    }

    private double PushAndSmooth(double nowSec, double gpuUtil, double windowSec)
    {
        _gpuSamples.Enqueue((nowSec, gpuUtil));
        var cutoff = nowSec - Math.Max(0.5, windowSec);
        while (_gpuSamples.Count > 1 && _gpuSamples.Peek().TimeSec <= cutoff)
        {
            _gpuSamples.Dequeue();
        }

        double sum = 0;
        foreach (var item in _gpuSamples)
        {
            sum += item.GpuUtil;
        }

        return _gpuSamples.Count > 0 ? sum / _gpuSamples.Count : gpuUtil;
    }

    private static bool IsFpsSatisfied(DynamicResConfig config, SteamVrFrameSnapshot vr)
    {
        if (config.TargetFps <= 0) return false;
        if (vr.AppFps <= 0.1) return false;
        return vr.AppFps >= config.TargetFps;
    }

    private static bool IsLowClockGuarded(DynamicResConfig config, GpuMetrics gpu, SteamVrFrameSnapshot vr)
    {
        if (!config.EnableLowClockGuard) return false;
        if (!gpu.IsLikelyPowerSavingLowClock) return false;

        if (vr.RefreshRateHz > 30f && vr.GpuFrameTimeMs > 0f)
        {
            var budgetMs = 1000.0f / vr.RefreshRateHz;
            if (vr.GpuFrameTimeMs >= budgetMs * 0.95f)
            {
                return false;
            }
        }

        return true;
    }

    private void EnterCooldown(double nowSec, double cooldownSec, ControllerState afterState, int appliedRes)
    {
        _state = ControllerState.Cooldown;
        _stateAfterCooldown = afterState;
        _cooldownEndSec = nowSec + Math.Max(0.5, cooldownSec);
        _lastAppliedResolutionPercent = appliedRes;
        _gpuSamples.Clear();
    }
}
