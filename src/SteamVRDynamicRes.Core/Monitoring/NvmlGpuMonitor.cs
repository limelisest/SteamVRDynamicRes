using System.Runtime.InteropServices;
using System.Text;
using SteamVRDynamicRes.Core.Models;

namespace SteamVRDynamicRes.Core.Monitoring;

/// <summary>
/// Directly queries NVIDIA driver nvml.dll via dynamic P/Invoke with zero external NuGet dependencies.
/// nvmlDeviceGetUtilizationRates().gpu measures 3D/Compute core occupancy and is separate from NVENC video encoding.
/// </summary>
public sealed class NvmlGpuMonitor : IGpuMonitor
{
    private const int NvmlSuccess = 0;
    private const uint NvmlClockGraphics = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlUtilization
    {
        public uint Gpu;
        public uint Memory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlMemory
    {
        public ulong Total;
        public ulong Free;
        public ulong Used;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlInitV2Delegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlShutdownDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetCountV2Delegate(out uint deviceCount);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetHandleByIndexV2Delegate(uint index, out IntPtr device);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetNameDelegate(IntPtr device, byte[] name, uint length);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetUtilizationRatesDelegate(IntPtr device, out NvmlUtilization utilization);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetMemoryInfoDelegate(IntPtr device, out NvmlMemory memory);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetClockInfoDelegate(IntPtr device, uint clockType, out uint clockMhz);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetMaxClockInfoDelegate(IntPtr device, uint clockType, out uint clockMhz);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetPowerUsageDelegate(IntPtr device, out uint milliwatts);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetPowerLimitDelegate(IntPtr device, out uint milliwatts);

    private IntPtr _libHandle;
    private bool _initialized;
    private bool _disposed;
    private string _initError = string.Empty;

    private NvmlInitV2Delegate? _nvmlInit;
    private NvmlShutdownDelegate? _nvmlShutdown;
    private NvmlDeviceGetCountV2Delegate? _getCount;
    private NvmlDeviceGetHandleByIndexV2Delegate? _getHandleByIndex;
    private NvmlDeviceGetNameDelegate? _getName;
    private NvmlDeviceGetUtilizationRatesDelegate? _getUtilization;
    private NvmlDeviceGetMemoryInfoDelegate? _getMemoryInfo;
    private NvmlDeviceGetClockInfoDelegate? _getClockInfo;
    private NvmlDeviceGetMaxClockInfoDelegate? _getMaxClockInfo;
    private NvmlDeviceGetPowerUsageDelegate? _getPowerUsage;
    private NvmlDeviceGetPowerLimitDelegate? _getEnforcedPowerLimit;
    private NvmlDeviceGetPowerLimitDelegate? _getPowerManagementLimit;

    private int _cachedGpuIndex = -1;
    private IntPtr _cachedDeviceHandle = IntPtr.Zero;
    private string _cachedGpuName = "NVIDIA GPU";
    private int _cachedMaxClockMhz;

    public NvmlGpuMonitor()
    {
        TryInitialize();
    }

    private void TryInitialize()
    {
        string[] candidatePaths =
        [
            "nvml.dll",
            Path.Combine(Environment.SystemDirectory, "nvml.dll"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvml.dll")
        ];

        foreach (var path in candidatePaths)
        {
            if (NativeLibrary.TryLoad(path, out _libHandle))
            {
                break;
            }
        }

        if (_libHandle == IntPtr.Zero)
        {
            _initError = "未找到 NVIDIA nvml.dll（需要 NVIDIA 显卡驱动）";
            return;
        }

        _nvmlInit = GetExport<NvmlInitV2Delegate>("nvmlInit_v2") ?? GetExport<NvmlInitV2Delegate>("nvmlInit");
        _nvmlShutdown = GetExport<NvmlShutdownDelegate>("nvmlShutdown");
        _getCount = GetExport<NvmlDeviceGetCountV2Delegate>("nvmlDeviceGetCount_v2") ?? GetExport<NvmlDeviceGetCountV2Delegate>("nvmlDeviceGetCount");
        _getHandleByIndex = GetExport<NvmlDeviceGetHandleByIndexV2Delegate>("nvmlDeviceGetHandleByIndex_v2") ?? GetExport<NvmlDeviceGetHandleByIndexV2Delegate>("nvmlDeviceGetHandleByIndex");
        _getName = GetExport<NvmlDeviceGetNameDelegate>("nvmlDeviceGetName");
        _getUtilization = GetExport<NvmlDeviceGetUtilizationRatesDelegate>("nvmlDeviceGetUtilizationRates");
        _getMemoryInfo = GetExport<NvmlDeviceGetMemoryInfoDelegate>("nvmlDeviceGetMemoryInfo");
        _getClockInfo = GetExport<NvmlDeviceGetClockInfoDelegate>("nvmlDeviceGetClockInfo");
        _getMaxClockInfo = GetExport<NvmlDeviceGetMaxClockInfoDelegate>("nvmlDeviceGetMaxClockInfo");
        _getPowerUsage = GetExport<NvmlDeviceGetPowerUsageDelegate>("nvmlDeviceGetPowerUsage");
        _getEnforcedPowerLimit = GetExport<NvmlDeviceGetPowerLimitDelegate>("nvmlDeviceGetEnforcedPowerLimit");
        _getPowerManagementLimit = GetExport<NvmlDeviceGetPowerLimitDelegate>("nvmlDeviceGetPowerManagementLimit");

        if (_nvmlInit == null || _getCount == null || _getHandleByIndex == null || _getUtilization == null)
        {
            _initError = "nvml.dll 缺少必要的导出口";
            return;
        }

        var rc = _nvmlInit();
        if (rc != NvmlSuccess)
        {
            _initError = $"nvmlInit 失败 (code={rc})";
            return;
        }

        _initialized = true;
    }

    private T? GetExport<T>(string name) where T : Delegate
    {
        if (_libHandle == IntPtr.Zero) return null;
        return NativeLibrary.TryGetExport(_libHandle, name, out var ptr)
            ? Marshal.GetDelegateForFunctionPointer<T>(ptr)
            : null;
    }

    public GpuMetrics Sample(int gpuIndex = 0)
    {
        if (_disposed || !_initialized)
        {
            return GpuMetrics.Unavailable(string.IsNullOrEmpty(_initError) ? "NVML 未初始化" : _initError);
        }

        if (_cachedDeviceHandle == IntPtr.Zero || _cachedGpuIndex != gpuIndex)
        {
            if (_getCount!(out var count) != NvmlSuccess || count == 0)
            {
                return GpuMetrics.Unavailable("未检测到 NVIDIA GPU");
            }

            var safeIndex = (uint)Math.Clamp(gpuIndex, 0, (int)count - 1);
            if (_getHandleByIndex!(safeIndex, out var handle) != NvmlSuccess || handle == IntPtr.Zero)
            {
                return GpuMetrics.Unavailable($"无法打开 GPU #{safeIndex}");
            }

            _cachedDeviceHandle = handle;
            _cachedGpuIndex = gpuIndex;
            _cachedGpuName = ReadGpuName(handle);
            _cachedMaxClockMhz = ReadMaxClock(handle);
        }

        var utilOk = _getUtilization!(_cachedDeviceHandle, out var util) == NvmlSuccess;
        if (!utilOk)
        {
            return GpuMetrics.Unavailable("NVML 读取 GPU 占用率失败");
        }

        double vramUsedMb = 0;
        double vramTotalMb = 0;
        if (_getMemoryInfo != null && _getMemoryInfo(_cachedDeviceHandle, out var mem) == NvmlSuccess)
        {
            vramUsedMb = mem.Used / (1024.0 * 1024.0);
            vramTotalMb = mem.Total / (1024.0 * 1024.0);
        }

        int clockMhz = 0;
        if (_getClockInfo != null && _getClockInfo(_cachedDeviceHandle, NvmlClockGraphics, out var clk) == NvmlSuccess)
        {
            clockMhz = (int)clk;
        }

        double powerDrawW = 0;
        if (_getPowerUsage != null && _getPowerUsage(_cachedDeviceHandle, out var pwMw) == NvmlSuccess)
        {
            powerDrawW = pwMw / 1000.0;
        }

        double powerLimitW = 0;
        if (_getEnforcedPowerLimit != null && _getEnforcedPowerLimit(_cachedDeviceHandle, out var plMw) == NvmlSuccess)
        {
            powerLimitW = plMw / 1000.0;
        }
        else if (_getPowerManagementLimit != null && _getPowerManagementLimit(_cachedDeviceHandle, out var pmlMw) == NvmlSuccess)
        {
            powerLimitW = pmlMw / 1000.0;
        }

        return new GpuMetrics(
            Available: true,
            GpuName: _cachedGpuName,
            SourceName: "NVML",
            GpuUtilizationPercent: util.Gpu,
            MemoryControllerUtilizationPercent: util.Memory,
            VramUsedMb: vramUsedMb,
            VramTotalMb: vramTotalMb,
            GraphicsClockMhz: clockMhz,
            MaxGraphicsClockMhz: _cachedMaxClockMhz,
            PowerDrawWatts: powerDrawW,
            PowerLimitWatts: powerLimitW);
    }

    private string ReadGpuName(IntPtr handle)
    {
        if (_getName == null) return "NVIDIA GPU";
        var buffer = new byte[128];
        if (_getName(handle, buffer, (uint)buffer.Length) != NvmlSuccess)
        {
            return "NVIDIA GPU";
        }

        var zeroIdx = Array.IndexOf(buffer, (byte)0);
        var len = zeroIdx >= 0 ? zeroIdx : buffer.Length;
        return Encoding.UTF8.GetString(buffer, 0, len).Trim();
    }

    private int ReadMaxClock(IntPtr handle)
    {
        if (_getMaxClockInfo != null && _getMaxClockInfo(handle, NvmlClockGraphics, out var maxClk) == NvmlSuccess)
        {
            return (int)maxClk;
        }

        return 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_initialized)
        {
            try
            {
                _nvmlShutdown?.Invoke();
            }
            catch
            {
                // Ignore shutdown errors.
            }
            _initialized = false;
        }

        if (_libHandle != IntPtr.Zero)
        {
            NativeLibrary.Free(_libHandle);
            _libHandle = IntPtr.Zero;
        }
    }
}
