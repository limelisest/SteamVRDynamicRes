using System.Runtime.InteropServices;
using SteamVRDynamicRes.Core.Models;

namespace SteamVRDynamicRes.Core.Monitoring;

/// <summary>
/// Universal Windows GPU monitor using WDDM Performance Counters (pdh.dll) + DXGI adapter LUID matching.
/// Works on NVIDIA, AMD, and Intel GPUs without any vendor-specific driver library.
/// </summary>
public sealed class WindowsPdhGpuMonitor : IGpuMonitor
{
    private const uint ErrorSuccess = 0;
    private const uint PdhMoreData = 0x800007D2;
    private const uint PdhFmtDouble = 0x00000200;

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhFmtCounterValue
    {
        public uint CStatus;
        public double DoubleValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhFmtCounterValueItem
    {
        public IntPtr SzName;
        public PdhFmtCounterValue FmtValue;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? szDataSource, nuint dwUserData, out IntPtr phQuery);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr hQuery, string szFullCounterPath, nuint dwUserData, out IntPtr phCounter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr hQuery);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(
        IntPtr hCounter,
        uint dwFormat,
        ref uint lpdwBufferSize,
        out uint lpdwItemCount,
        IntPtr itemBuffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr hQuery);

    private readonly IReadOnlyList<GpuAdapterInfo> _adapters;
    private IntPtr _query;
    private IntPtr _gpu3dCounter;
    private IntPtr _vramCounter;
    private bool _initialized;
    private bool _hasPrimedFirstSample;
    private bool _disposed;
    private string _initError = string.Empty;

    public WindowsPdhGpuMonitor()
    {
        _adapters = DxgiAdapterEnumerator.EnumerateHardwareAdapters();
        TryInitialize();
    }

    public bool IsAvailable => _initialized && !_disposed;

    private void TryInitialize()
    {
        if (!OperatingSystem.IsWindows())
        {
            _initError = "仅支持 Windows";
            return;
        }

        var rc = PdhOpenQueryW(null, 0, out _query);
        if (rc != ErrorSuccess || _query == IntPtr.Zero)
        {
            _initError = $"PDH 初始化失败 (0x{rc:X8})";
            return;
        }

        var rc3d = PdhAddEnglishCounterW(
            _query,
            @"\GPU Engine(*engtype_3D)\Utilization Percentage",
            0,
            out _gpu3dCounter);
        if (rc3d != ErrorSuccess)
        {
            _initError = $"无法读取 GPU Engine 计数器 (0x{rc3d:X8})";
            PdhCloseQuery(_query);
            _query = IntPtr.Zero;
            return;
        }

        // Dedicated VRAM counter is optional; if unavailable we still report 3D utilization cleanly.
        PdhAddEnglishCounterW(
            _query,
            @"\GPU Adapter Memory(*)\Dedicated Usage",
            0,
            out _vramCounter);

        // Prime first sample because rate counters require two collections.
        PdhCollectQueryData(_query);
        _initialized = true;
    }

    public GpuMetrics Sample(int gpuIndex = 0)
    {
        if (_disposed || !_initialized)
        {
            return GpuMetrics.Unavailable(string.IsNullOrEmpty(_initError) ? "通用 GPU 监控未初始化" : _initError);
        }

        var adapter = SelectAdapter(gpuIndex);
        var luidToken = adapter?.LuidToken;

        var collectRc = PdhCollectQueryData(_query);
        if (collectRc != ErrorSuccess)
        {
            return GpuMetrics.Unavailable($"PDH 采样失败 (0x{collectRc:X8})");
        }

        if (!_hasPrimedFirstSample)
        {
            _hasPrimedFirstSample = true;
        }

        var util3d = ReadCounterSum(_gpu3dCounter, luidToken);
        var clampedUtil = Math.Clamp(util3d, 0.0, 100.0);

        double vramUsedMb = 0;
        if (_vramCounter != IntPtr.Zero)
        {
            var bytes = ReadCounterSum(_vramCounter, luidToken);
            if (bytes > 0)
            {
                vramUsedMb = bytes / (1024.0 * 1024.0);
            }
        }

        return new GpuMetrics(
            Available: true,
            GpuName: adapter?.Name ?? "通用显卡 (WDDM)",
            SourceName: "通用(PDH)",
            GpuUtilizationPercent: clampedUtil,
            MemoryControllerUtilizationPercent: 0,
            VramUsedMb: vramUsedMb,
            VramTotalMb: adapter?.DedicatedVramTotalMb ?? 0,
            GraphicsClockMhz: 0,
            MaxGraphicsClockMhz: 0,
            PowerDrawWatts: 0,
            PowerLimitWatts: 0);
    }

    private GpuAdapterInfo? SelectAdapter(int gpuIndex)
    {
        if (_adapters.Count == 0) return null;
        var idx = Math.Clamp(gpuIndex, 0, _adapters.Count - 1);
        return _adapters[idx];
    }

    private static double ReadCounterSum(IntPtr counterHandle, string? luidToken)
    {
        uint bufferSize = 0;
        var rc = PdhGetFormattedCounterArrayW(counterHandle, PdhFmtDouble, ref bufferSize, out var itemCount, IntPtr.Zero);
        if (rc != PdhMoreData || bufferSize == 0)
        {
            return 0;
        }

        var buffer = Marshal.AllocHGlobal((int)bufferSize);
        try
        {
            rc = PdhGetFormattedCounterArrayW(counterHandle, PdhFmtDouble, ref bufferSize, out itemCount, buffer);
            if (rc != ErrorSuccess || itemCount == 0)
            {
                return 0;
            }

            var itemSize = Marshal.SizeOf<PdhFmtCounterValueItem>();
            double matchedSum = 0;
            double allSum = 0;
            var matchedAny = false;

            for (var i = 0; i < itemCount; i++)
            {
                var item = Marshal.PtrToStructure<PdhFmtCounterValueItem>(IntPtr.Add(buffer, i * itemSize));
                if (item.FmtValue.CStatus != 0 && item.FmtValue.CStatus != 1)
                {
                    continue;
                }

                var val = item.FmtValue.DoubleValue;
                if (double.IsNaN(val) || double.IsInfinity(val) || val < 0)
                {
                    continue;
                }

                allSum += val;

                if (!string.IsNullOrEmpty(luidToken) && item.SzName != IntPtr.Zero)
                {
                    var name = Marshal.PtrToStringUni(item.SzName);
                    if (name != null && name.Contains(luidToken, StringComparison.OrdinalIgnoreCase))
                    {
                        matchedSum += val;
                        matchedAny = true;
                    }
                }
            }

            return !string.IsNullOrEmpty(luidToken)
                ? (matchedAny ? matchedSum : 0.0)
                : allSum;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_query != IntPtr.Zero)
        {
            PdhCloseQuery(_query);
            _query = IntPtr.Zero;
        }
    }
}
