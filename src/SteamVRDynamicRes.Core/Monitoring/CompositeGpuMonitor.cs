using SteamVRDynamicRes.Core.Models;

namespace SteamVRDynamicRes.Core.Monitoring;

public enum GpuMonitorMode
{
    Auto = 0,
    Nvml = 1,
    AmdAdlx = 2,
    WindowsGeneric = 3
}

/// <summary>
/// Selects among NVIDIA NVML, AMD ADLX, and Universal Windows PDH+DXGI (Intel / fallback).
/// In Auto mode, picks the native vendor backend matching the currently selected GPU adapter,
/// falling back cleanly to Windows PDH+DXGI whenever needed.
/// </summary>
public sealed class CompositeGpuMonitor : IGpuMonitor
{
    private readonly Func<GpuMonitorMode> _modeProvider;
    private readonly Func<string?> _selectedGpuLuidProvider;
    private readonly IReadOnlyList<GpuAdapterInfo> _adapters;

    private NvmlGpuMonitor? _nvml;
    private AdlxGpuMonitor? _adlx;
    private WindowsPdhGpuMonitor? _pdh;
    private bool _disposed;

    public CompositeGpuMonitor(
        Func<GpuMonitorMode>? modeProvider = null,
        Func<string?>? selectedGpuLuidProvider = null)
    {
        _modeProvider = modeProvider ?? (() => GpuMonitorMode.Auto);
        _selectedGpuLuidProvider = selectedGpuLuidProvider ?? (() => null);
        _adapters = DxgiAdapterEnumerator.EnumerateHardwareAdapters();
    }

    public IReadOnlyList<GpuAdapterInfo> AvailableAdapters => _adapters;

    public GpuMetrics Sample(int gpuIndex = 0)
    {
        if (_disposed)
        {
            return GpuMetrics.Unavailable("监控已释放");
        }

        var selectedAdapter = ResolveAdapter(gpuIndex);
        var resolvedIndex = selectedAdapter?.Index ?? gpuIndex;
        var mode = _modeProvider();

        return mode switch
        {
            GpuMonitorMode.Nvml => GetNvml().Sample(ResolveVendorIndex(selectedAdapter, 0x10DE, gpuIndex)),
            GpuMonitorMode.AmdAdlx => GetAdlx().SampleByName(selectedAdapter?.Name, ResolveVendorIndex(selectedAdapter, 0x1002, gpuIndex)),
            GpuMonitorMode.WindowsGeneric => GetPdh().Sample(resolvedIndex),
            _ => SampleAuto(selectedAdapter, resolvedIndex, gpuIndex)
        };
    }

    private GpuAdapterInfo? ResolveAdapter(int fallbackIndex)
    {
        if (_adapters.Count == 0) return null;

        var preferredLuid = _selectedGpuLuidProvider();
        if (!string.IsNullOrWhiteSpace(preferredLuid))
        {
            foreach (var a in _adapters)
            {
                if (string.Equals(a.LuidToken, preferredLuid, StringComparison.OrdinalIgnoreCase))
                {
                    return a;
                }
            }
        }

        return _adapters[Math.Clamp(fallbackIndex, 0, _adapters.Count - 1)];
    }

    private int ResolveVendorIndex(GpuAdapterInfo? target, uint vendorId, int fallback)
    {
        if (target == null) return Math.Max(0, fallback);
        var vendorIdx = 0;
        foreach (var a in _adapters)
        {
            if (a.VendorId != vendorId) continue;
            if (string.Equals(a.LuidToken, target.LuidToken, StringComparison.OrdinalIgnoreCase))
            {
                return vendorIdx;
            }
            vendorIdx++;
        }

        return 0;
    }

    private GpuMetrics SampleAuto(GpuAdapterInfo? adapter, int resolvedIndex, int fallbackIndex)
    {
        if (adapter?.VendorId == 0x10DE)
        {
            var nvml = GetNvml().Sample(ResolveVendorIndex(adapter, 0x10DE, fallbackIndex));
            if (nvml.Available) return nvml;
        }
        else if (adapter?.VendorId == 0x1002)
        {
            var adlx = GetAdlx().SampleByName(adapter.Name, ResolveVendorIndex(adapter, 0x1002, fallbackIndex));
            if (adlx.Available) return adlx;
        }
        else if (adapter == null)
        {
            var nvml = GetNvml().Sample(fallbackIndex);
            if (nvml.Available) return nvml;
            var adlx = GetAdlx().Sample(fallbackIndex);
            if (adlx.Available) return adlx;
        }

        var pdh = GetPdh().Sample(resolvedIndex);
        if (pdh.Available) return pdh;

        // Final fallback if PDH unavailable
        var finalNvml = GetNvml().Sample(0);
        return finalNvml.Available ? finalNvml : GetAdlx().Sample(0);
    }

    private NvmlGpuMonitor GetNvml() => _nvml ??= new NvmlGpuMonitor();
    private AdlxGpuMonitor GetAdlx() => _adlx ??= new AdlxGpuMonitor();
    private WindowsPdhGpuMonitor GetPdh() => _pdh ??= new WindowsPdhGpuMonitor();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _nvml?.Dispose();
        _adlx?.Dispose();
        _pdh?.Dispose();
    }
}
