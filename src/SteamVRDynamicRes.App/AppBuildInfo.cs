using System.Reflection;

namespace SteamVRDynamicRes.App;

public static class AppBuildInfo
{
    private static readonly Assembly EntryAssembly = typeof(AppBuildInfo).Assembly;

    public static string ProductName => "SteamVR DynamicRes";

    public static string Version =>
        EntryAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?.Split('+')[0]
        ?? EntryAssembly.GetName().Version?.ToString(3)
        ?? "0.2.0";

    public static string Author => GetMeta("Author", "limelisest");

    public static string GitHubUrl => GetMeta("GitHubUrl", "https://github.com/limelisest/SteamVRDynamicRes");

    public static string BuildTime => GetMeta("BuildTime", "Unknown");

    private static string GetMeta(string key, string fallback)
    {
        foreach (var attr in EntryAssembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (string.Equals(attr.Key, key, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(attr.Value))
            {
                return attr.Value;
            }
        }

        return fallback;
    }
}
