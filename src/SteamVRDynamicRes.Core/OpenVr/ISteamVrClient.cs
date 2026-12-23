using SteamVRDynamicRes.Core.Models;

namespace SteamVRDynamicRes.Core.OpenVr;

public interface ISteamVrClient : IDisposable
{
    bool IsConnected { get; }
    int? OriginalResolutionPercent { get; }

    event Action? Connected;
    event Action? SteamVrQuitPending;
    event Action? SteamVrQuitRequested;

    SteamVrFrameSnapshot Poll();
    bool TrySetResolutionPercent(int percent, out string error);
    bool TryRestoreOriginalResolution(out string statusMessage);
    bool TryGetAutoLaunch(out bool enabled);
    bool TrySyncAutoLaunch(bool? desiredAutoLaunch, bool startMinimized, out bool resultingAutoLaunch, out string status);
}
