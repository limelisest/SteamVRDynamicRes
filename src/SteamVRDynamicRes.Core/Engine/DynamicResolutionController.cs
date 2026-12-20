using SteamVRDynamicRes.Core.Models;

namespace SteamVRDynamicRes.Core.Engine;

/// <summary>
/// Deterministic four-state hysteresis controller driven primarily by GPU 3D occupancy:
///   Idle --(GPU >= 90% held for N sec &amp; FPS &lt; target)--> ScalingDown
///   ScalingDown --(keeps stepping down with cooldown until GPU &lt;= 80% or FPS >= target or min/breaker)--> Idle
///   Idle --(Res &lt; max &amp; GPU &lt;= 65% held for M sec)--> ScalingUp
///   ScalingUp --(steps up periodically until GPU > 78% or Res == max)--> Idle
/// </summary>
public sealed class DynamicResolutionController
{
    private readonly Queue<(double TimeSec, double GpuUtil)> _gpuSamples = new();

    private ControllerState _state = ControllerState.Idle;
    private ControllerState _stateAfterCooldown = ControllerState.Idle;

    private double _cooldownEndSec;
    private double _highLoadSinceSec = -1;
    private double _lowLoadSinceSec = -1;
    private double _breakerRecoverySinceSec = -1;
    private double _lastScaleUpSec = -1;

    private bool _wasLoadingScene;
    private bool _expectingDownEffectCheck;
    private float _preStepGpuFrameMs;
    private double _preStepFps;
    private double _preStepGpuUtil;
    private int _ineffectiveDownSteps;
    private int _lastAppliedResolutionPercent;

    public ControllerState CurrentState => _state;

    public void Reset()
    {
        _gpuSamples.Clear();
        _state = ControllerState.Idle;
        _stateAfterCooldown = ControllerState.Idle;
        _cooldownEndSec = 0;
        _highLoadSinceSec = -1;
        _lowLoadSinceSec = -1;
        _breakerRecoverySinceSec = -1;
        _lastScaleUpSec = -1;
        _wasLoadingScene = false;
        _expectingDownEffectCheck = false;
        _ineffectiveDownSteps = 0;
        _lastAppliedResolutionPercent = 0;
    }

    /// <summary>
    /// Call when the user manually overrides the resolution so timers and circuit breaker reset cleanly.
    /// </summary>
    public void NotifyManualOverride(int newResolutionPercent, double nowSec)
    {
        _lastAppliedResolutionPercent = newResolutionPercent;
        _highLoadSinceSec = -1;
        _lowLoadSinceSec = -1;
        _breakerRecoverySinceSec = -1;
        _ineffectiveDownSteps = 0;
        _expectingDownEffectCheck = false;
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
            _state = ControllerState.WaitingForApp;
            return new ControllerDecision(ControllerState.WaitingForApp, null, "等待游戏启动", false, gpu.GpuUtilizationPercent, 0);
        }

        if (!string.IsNullOrEmpty(config.TargetAppFilter) &&
            !vr.SceneAppKey.Contains(config.TargetAppFilter, StringComparison.OrdinalIgnoreCase))
        {
            _highLoadSinceSec = -1;
            _lowLoadSinceSec = -1;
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
                return new ControllerDecision(_state, null, "加载中", false, PushAndSmooth(nowSec, gpu.GpuUtilizationPercent, config.SampleWindowSeconds), 0);
            }

            if (_wasLoadingScene)
            {
                _wasLoadingScene = false;
                _ineffectiveDownSteps = 0;
                _expectingDownEffectCheck = false;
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
                // Keep only fresh samples near the end of cooldown so post-change GPU load is clean.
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

            // Cooldown finished -> check stall circuit breaker if we just stepped down.
            if (_expectingDownEffectCheck)
            {
                _expectingDownEffectCheck = false;
                if (config.EnableStallCircuitBreaker && IsStepDownIneffective(vr, smoothedGpu))
                {
                    _ineffectiveDownSteps++;
                    if (_ineffectiveDownSteps >= 2)
                    {
                        _state = ControllerState.CircuitBreakerTripped;
                        _breakerRecoverySinceSec = -1;
                        _highLoadSinceSec = -1;
                        return new ControllerDecision(
                            ControllerState.CircuitBreakerTripped,
                            null,
                            "连续降档无改善，已停止",
                            false,
                            smoothedGpu,
                            0);
                    }
                }
                else
                {
                    _ineffectiveDownSteps = 0;
                }
            }

            _state = _stateAfterCooldown;
        }

        // Circuit breaker state: stay paused from scaling down until GPU load drops cleanly below stop threshold.
        if (_state == ControllerState.CircuitBreakerTripped)
        {
            if (smoothedGpu <= config.ScaleDownStopGpuPercent || fpsSatisfied)
            {
                if (_breakerRecoverySinceSec < 0) _breakerRecoverySinceSec = nowSec;
                if (nowSec - _breakerRecoverySinceSec >= 3.0)
                {
                    _state = ControllerState.Idle;
                    _ineffectiveDownSteps = 0;
                    _breakerRecoverySinceSec = -1;
                    return new ControllerDecision(ControllerState.Idle, null, "已恢复调节", false, smoothedGpu, 0);
                }
            }
            else
            {
                _breakerRecoverySinceSec = -1;
            }

            return new ControllerDecision(
                ControllerState.CircuitBreakerTripped,
                null,
                "降档无改善，等待负载下降",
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
                _ineffectiveDownSteps = 0;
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
                _ineffectiveDownSteps = 0;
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
                _state = ControllerState.Idle;
                _highLoadSinceSec = -1;
                return new ControllerDecision(
                    ControllerState.Idle,
                    null,
                    $"已达下限 {config.MinResolutionPercent}%",
                    false,
                    smoothedGpu,
                    0);
            }

            var stepDown = smoothedGpu >= 97.0
                ? config.HeavyLoadStepDownPercent
                : config.LightLoadStepDownPercent;
            var nextRes = Math.Max(config.MinResolutionPercent, currentRes - stepDown);

            RecordPreStepBaseline(vr, smoothedGpu);
            EnterCooldown(nowSec, config.CooldownSeconds, ControllerState.ScalingDown, nextRes);
            return new ControllerDecision(
                ControllerState.ScalingDown,
                nextRes,
                $"降档 {currentRes}% → {nextRes}%",
                true,
                smoothedGpu,
                0);
        }

        // Active ScalingUp state: slowly restore clarity while GPU remains comfortably low.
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

        // Idle state: monitor for sustained high load (>= Trigger) or sustained low load (<= ScaleUpTrigger).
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
                _ineffectiveDownSteps = 0;
                RecordPreStepBaseline(vr, smoothedGpu);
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

        if (currentRes < config.MaxResolutionPercent &&
            smoothedGpu <= config.ScaleUpTriggerGpuPercent)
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

        // If compositor reports GPU frame time actually exceeds HMD refresh budget, do NOT block scaling.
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

    private void RecordPreStepBaseline(SteamVrFrameSnapshot vr, double smoothedGpu)
    {
        _expectingDownEffectCheck = true;
        _preStepGpuFrameMs = vr.GpuFrameTimeMs;
        _preStepFps = vr.AppFps;
        _preStepGpuUtil = smoothedGpu;
    }

    private bool IsStepDownIneffective(SteamVrFrameSnapshot vr, double postSmoothedGpu)
    {
        // Only evaluate stall when we have real GPU frametime telemetry.
        if (_preStepGpuFrameMs <= 0.5f || vr.GpuFrameTimeMs <= 0.5f)
        {
            return false;
        }

        var gpuTimeImproved = (_preStepGpuFrameMs - vr.GpuFrameTimeMs) / _preStepGpuFrameMs >= 0.03f;
        var fpsImproved = vr.AppFps - _preStepFps >= 2.0;
        var utilDropped = _preStepGpuUtil - postSmoothedGpu >= 2.0;

        return !gpuTimeImproved && !fpsImproved && !utilDropped;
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
