using System.Runtime.InteropServices;
using SteamVRDynamicRes.Core.Models;

namespace SteamVRDynamicRes.Core.Monitoring;

/// <summary>
/// Direct zero-dependency wrapper for AMD's official amdadlx64.dll (ADLX SDK).
/// Supports AMD discrete GPUs (RX 5000/6000/7000/9000+) and Ryzen integrated graphics,
/// reading GPU usage, VRAM usage/total, core clock, and board power.
/// </summary>
public sealed unsafe class AdlxGpuMonitor : IGpuMonitor
{
    private const int AdlxOk = 0;
    private const int GpuTypeDiscrete = 2;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AdlxQueryFullVersionDelegate(out ulong fullVersion);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AdlxInitializeDelegate(ulong version, out IntPtr ppSystem);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AdlxTerminateDelegate();

    private sealed record AdlxGpuEntry(
        IntPtr Handle,
        string Name,
        bool IsDiscrete,
        uint TotalVramMb);

    private IntPtr _libHandle;
    private IntPtr _systemPtr;
    private IntPtr _perfServicesPtr;
    private AdlxTerminateDelegate? _terminate;
    private readonly List<AdlxGpuEntry> _gpus = [];
    private bool _initialized;
    private bool _disposed;
    private string _initError = string.Empty;

    public AdlxGpuMonitor()
    {
        TryInitialize();
    }

    public bool IsAvailable => _initialized && !_disposed && _gpus.Count > 0;

    private void TryInitialize()
    {
        if (!OperatingSystem.IsWindows())
        {
            _initError = "仅支持 Windows";
            return;
        }

        string[] candidatePaths =
        [
            "amdadlx64.dll",
            Path.Combine(Environment.SystemDirectory, "amdadlx64.dll")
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
            _initError = "未找到 AMD amdadlx64.dll";
            return;
        }

        var queryVer = GetExport<AdlxQueryFullVersionDelegate>("ADLXQueryFullVersion");
        var initFn = GetExport<AdlxInitializeDelegate>("ADLXInitialize");
        _terminate = GetExport<AdlxTerminateDelegate>("ADLXTerminate");

        if (queryVer == null || initFn == null || _terminate == null)
        {
            _initError = "amdadlx64.dll 缺少导出函数";
            return;
        }

        if (queryVer(out var fullVersion) != AdlxOk || fullVersion == 0)
        {
            _initError = "ADLXQueryFullVersion 失败";
            return;
        }

        var initRc = initFn(fullVersion, out _systemPtr);
        if (initRc != AdlxOk || _systemPtr == IntPtr.Zero)
        {
            _initError = $"ADLXInitialize 失败 (code={initRc})";
            return;
        }

        try
        {
            var sysVtbl = *(IntPtr**)_systemPtr;

            // IADLXSystemVtbl[9] = GetPerformanceMonitoringServices
            var getPerf = (delegate* unmanaged[Stdcall]<IntPtr, out IntPtr, int>)sysVtbl[9];
            if (getPerf(_systemPtr, out _perfServicesPtr) != AdlxOk || _perfServicesPtr == IntPtr.Zero)
            {
                _initError = "无法获取 ADLX 性能监控服务";
                ShutdownAdlx();
                return;
            }

            // IADLXSystemVtbl[1] = GetGPUs
            var getGpus = (delegate* unmanaged[Stdcall]<IntPtr, out IntPtr, int>)sysVtbl[1];
            if (getGpus(_systemPtr, out var gpuListPtr) != AdlxOk || gpuListPtr == IntPtr.Zero)
            {
                _initError = "未枚举到 AMD GPU";
                ShutdownAdlx();
                return;
            }

            try
            {
                var listVtbl = *(IntPtr**)gpuListPtr;
                // IADLXGPUListVtbl[3] = Size, [11] = At_GPUList
                var sizeFn = (delegate* unmanaged[Stdcall]<IntPtr, uint>)listVtbl[3];
                var atFn = (delegate* unmanaged[Stdcall]<IntPtr, uint, out IntPtr, int>)listVtbl[11];

                var count = sizeFn(gpuListPtr);
                for (uint i = 0; i < count; i++)
                {
                    if (atFn(gpuListPtr, i, out var gpuPtr) == AdlxOk && gpuPtr != IntPtr.Zero)
                    {
                        _gpus.Add(ReadGpuEntry(gpuPtr));
                    }
                }
            }
            finally
            {
                ReleaseInterface(gpuListPtr);
            }

            // Put discrete AMD GPUs ahead of integrated GPUs, then larger VRAM first.
            _gpus.Sort((a, b) =>
            {
                var d = b.IsDiscrete.CompareTo(a.IsDiscrete);
                return d != 0 ? d : b.TotalVramMb.CompareTo(a.TotalVramMb);
            });

            if (_gpus.Count == 0)
            {
                _initError = "未检测到 AMD 显卡";
                ShutdownAdlx();
                return;
            }

            _initialized = true;
        }
        catch (Exception ex)
        {
            _initError = $"ADLX 初始化异常: {ex.Message}";
            ShutdownAdlx();
        }
    }

    private static AdlxGpuEntry ReadGpuEntry(IntPtr gpuPtr)
    {
        var vtbl = *(IntPtr**)gpuPtr;
        // IADLXGPUVtbl[5] = Type, [7] = Name, [11] = TotalVRAM
        var typeFn = (delegate* unmanaged[Stdcall]<IntPtr, out int, int>)vtbl[5];
        var nameFn = (delegate* unmanaged[Stdcall]<IntPtr, out IntPtr, int>)vtbl[7];
        var vramFn = (delegate* unmanaged[Stdcall]<IntPtr, out uint, int>)vtbl[11];

        var isDiscrete = typeFn(gpuPtr, out var gpuType) == AdlxOk && gpuType == GpuTypeDiscrete;

        var name = "AMD Radeon GPU";
        if (nameFn(gpuPtr, out var namePtr) == AdlxOk && namePtr != IntPtr.Zero)
        {
            var raw = Marshal.PtrToStringAnsi(namePtr);
            if (!string.IsNullOrWhiteSpace(raw)) name = raw.Trim();
        }

        uint totalVramMb = 0;
        vramFn(gpuPtr, out totalVramMb);

        return new AdlxGpuEntry(gpuPtr, name, isDiscrete, totalVramMb);
    }

    public GpuMetrics Sample(int gpuIndex = 0) => SampleInternal(SelectByIndex(gpuIndex));

    public GpuMetrics SampleByName(string? preferredName, int fallbackIndex = 0)
    {
        if (!string.IsNullOrWhiteSpace(preferredName))
        {
            foreach (var g in _gpus)
            {
                if (g.Name.Equals(preferredName, StringComparison.OrdinalIgnoreCase) ||
                    g.Name.Contains(preferredName, StringComparison.OrdinalIgnoreCase) ||
                    preferredName.Contains(g.Name, StringComparison.OrdinalIgnoreCase))
                {
                    return SampleInternal(g);
                }
            }
        }

        return SampleInternal(SelectByIndex(fallbackIndex));
    }

    private AdlxGpuEntry? SelectByIndex(int gpuIndex)
    {
        if (_gpus.Count == 0) return null;
        return _gpus[Math.Clamp(gpuIndex, 0, _gpus.Count - 1)];
    }

    private GpuMetrics SampleInternal(AdlxGpuEntry? gpu)
    {
        if (_disposed || !_initialized || gpu == null || _perfServicesPtr == IntPtr.Zero)
        {
            return GpuMetrics.Unavailable(string.IsNullOrEmpty(_initError) ? "AMD ADLX 未初始化" : _initError);
        }

        var perfVtbl = *(IntPtr**)_perfServicesPtr;
        // IADLXPerformanceMonitoringServicesVtbl[18] = GetCurrentGPUMetrics
        var getMetrics = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, out IntPtr, int>)perfVtbl[18];
        if (getMetrics(_perfServicesPtr, gpu.Handle, out var metricsPtr) != AdlxOk || metricsPtr == IntPtr.Zero)
        {
            return GpuMetrics.Unavailable("ADLX 读取 GPU 指标失败");
        }

        try
        {
            var mVtbl = *(IntPtr**)metricsPtr;
            // IADLXGPUMetricsVtbl: [4]=GPUUsage, [5]=GPUClockSpeed, [9]=GPUPower, [10]=GPUTotalBoardPower, [12]=GPUVRAM
            var usageFn = (delegate* unmanaged[Stdcall]<IntPtr, out double, int>)mVtbl[4];
            var clockFn = (delegate* unmanaged[Stdcall]<IntPtr, out int, int>)mVtbl[5];
            var powerFn = (delegate* unmanaged[Stdcall]<IntPtr, out double, int>)mVtbl[9];
            var tbpFn = (delegate* unmanaged[Stdcall]<IntPtr, out double, int>)mVtbl[10];
            var vramFn = (delegate* unmanaged[Stdcall]<IntPtr, out int, int>)mVtbl[12];

            double usage = 0;
            var hasUsage = usageFn(metricsPtr, out usage) == AdlxOk && !double.IsNaN(usage);
            if (!hasUsage) usage = 0;

            int clockMhz = 0;
            if (clockFn(metricsPtr, out var clk) == AdlxOk && clk > 0) clockMhz = clk;

            double powerW = 0;
            if (tbpFn(metricsPtr, out var tbp) == AdlxOk && !double.IsNaN(tbp) && tbp > 0)
            {
                powerW = tbp;
            }
            else if (powerFn(metricsPtr, out var pwr) == AdlxOk && !double.IsNaN(pwr) && pwr > 0)
            {
                powerW = pwr;
            }

            double vramUsedMb = 0;
            if (vramFn(metricsPtr, out var vram) == AdlxOk && vram >= 0)
            {
                vramUsedMb = vram;
            }

            return new GpuMetrics(
                Available: true,
                GpuName: gpu.Name,
                SourceName: "AMD ADLX",
                GpuUtilizationPercent: Math.Clamp(usage, 0.0, 100.0),
                MemoryControllerUtilizationPercent: 0,
                VramUsedMb: vramUsedMb,
                VramTotalMb: gpu.TotalVramMb,
                GraphicsClockMhz: clockMhz,
                MaxGraphicsClockMhz: 0,
                PowerDrawWatts: powerW,
                PowerLimitWatts: 0);
        }
        finally
        {
            ReleaseInterface(metricsPtr);
        }
    }

    private T? GetExport<T>(string name) where T : Delegate
    {
        if (_libHandle == IntPtr.Zero) return null;
        return NativeLibrary.TryGetExport(_libHandle, name, out var ptr)
            ? Marshal.GetDelegateForFunctionPointer<T>(ptr)
            : null;
    }

    private static void ReleaseInterface(IntPtr ptr)
    {
        if (ptr == IntPtr.Zero) return;
        var vtbl = *(IntPtr**)ptr;
        var release = (delegate* unmanaged[Stdcall]<IntPtr, int>)vtbl[1];
        release(ptr);
    }

    private void ShutdownAdlx()
    {
        foreach (var g in _gpus)
        {
            ReleaseInterface(g.Handle);
        }
        _gpus.Clear();

        if (_perfServicesPtr != IntPtr.Zero)
        {
            ReleaseInterface(_perfServicesPtr);
            _perfServicesPtr = IntPtr.Zero;
        }

        if (_systemPtr != IntPtr.Zero)
        {
            _systemPtr = IntPtr.Zero;
            try
            {
                _terminate?.Invoke();
            }
            catch
            {
                // Ignore teardown error.
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _initialized = false;

        ShutdownAdlx();

        if (_libHandle != IntPtr.Zero)
        {
            NativeLibrary.Free(_libHandle);
            _libHandle = IntPtr.Zero;
        }
    }
}
