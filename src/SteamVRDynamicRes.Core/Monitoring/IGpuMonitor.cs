using SteamVRDynamicRes.Core.Models;

namespace SteamVRDynamicRes.Core.Monitoring;

public interface IGpuMonitor : IDisposable
{
    GpuMetrics Sample(int gpuIndex = 0);
}
