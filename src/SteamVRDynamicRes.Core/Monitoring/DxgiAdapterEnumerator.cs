using System.Runtime.InteropServices;

namespace SteamVRDynamicRes.Core.Monitoring;

public sealed record GpuAdapterInfo(
    int Index,
    string Name,
    uint VendorId,
    uint LuidLowPart,
    int LuidHighPart,
    double DedicatedVramTotalMb,
    bool IsSoftware)
{
    public string LuidToken => $"luid_0x{(uint)LuidHighPart:X8}_0x{LuidLowPart:X8}";

    public string VendorName => VendorId switch
    {
        0x10DE => "NVIDIA",
        0x1002 => "AMD",
        0x8086 => "Intel",
        _ => "GPU"
    };
}

/// <summary>
/// Enumerates hardware GPU adapters via dxgi.dll (works identically on NVIDIA, AMD, and Intel).
/// </summary>
public static unsafe class DxgiAdapterEnumerator
{
    private const uint DxgiErrorNotFound = 0x887A0002;
    private const uint DxgiAdapterFlagSoftware = 2;

    private static readonly Guid IidIDxgiFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DxgiAdapterDesc1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public Luid AdapterLuid;
        public uint Flags;
    }

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(in Guid riid, out IntPtr ppFactory);

    public static IReadOnlyList<GpuAdapterInfo> EnumerateHardwareAdapters()
    {
        var result = new List<GpuAdapterInfo>();
        if (!OperatingSystem.IsWindows())
        {
            return result;
        }

        IntPtr factory = IntPtr.Zero;
        try
        {
            var hr = CreateDXGIFactory1(IidIDxgiFactory1, out factory);
            if (hr < 0 || factory == IntPtr.Zero)
            {
                return result;
            }

            var factoryVtbl = *(IntPtr**)factory;
            var enumAdapters1 = (delegate* unmanaged[Stdcall]<IntPtr, uint, out IntPtr, int>)factoryVtbl[12];

            for (uint i = 0; i < 16; i++)
            {
                var enumHr = enumAdapters1(factory, i, out var adapter);
                if ((uint)enumHr == DxgiErrorNotFound || enumHr < 0 || adapter == IntPtr.Zero)
                {
                    break;
                }

                try
                {
                    var adapterVtbl = *(IntPtr**)adapter;
                    var getDesc1 = (delegate* unmanaged[Stdcall]<IntPtr, out DxgiAdapterDesc1, int>)adapterVtbl[10];
                    if (getDesc1(adapter, out var desc) >= 0)
                    {
                        var isSoftware = (desc.Flags & DxgiAdapterFlagSoftware) != 0;
                        if (!isSoftware)
                        {
                            result.Add(new GpuAdapterInfo(
                                Index: result.Count,
                                Name: (desc.Description ?? "GPU").Trim(),
                                VendorId: desc.VendorId,
                                LuidLowPart: desc.AdapterLuid.LowPart,
                                LuidHighPart: desc.AdapterLuid.HighPart,
                                DedicatedVramTotalMb: desc.DedicatedVideoMemory / (1024.0 * 1024.0),
                                IsSoftware: false));
                        }
                    }
                }
                finally
                {
                    ReleaseCom(adapter);
                }
            }
        }
        catch
        {
            // Ignore DXGI failures and let caller handle empty list.
        }
        finally
        {
            if (factory != IntPtr.Zero)
            {
                ReleaseCom(factory);
            }
        }

        // Sort discrete GPUs with larger dedicated VRAM first (e.g., discrete GPU before iGPU).
        result.Sort((a, b) => b.DedicatedVramTotalMb.CompareTo(a.DedicatedVramTotalMb));

        // Deduplicate phantom/virtual duplicate adapters that share identical VendorId + Name + VRAM
        // (common with virtual display/streaming drivers), keeping the primary active LUID first.
        var deduped = new List<GpuAdapterInfo>(result.Count);
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in result)
        {
            var key = $"{item.VendorId:X4}|{item.Name}|{(long)Math.Round(item.DedicatedVramTotalMb)}";
            if (seenKeys.Add(key))
            {
                deduped.Add(item with { Index = deduped.Count });
            }
        }

        return deduped;
    }

    private static void ReleaseCom(IntPtr ptr)
    {
        if (ptr == IntPtr.Zero) return;
        var vtbl = *(IntPtr**)ptr;
        var release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)vtbl[2];
        release(ptr);
    }
}
