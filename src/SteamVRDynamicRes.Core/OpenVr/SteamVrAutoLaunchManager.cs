using System.Text;
using System.Text.Json;
using SteamVRDynamicRes.Core.Localization;
using Valve.VR;

namespace SteamVRDynamicRes.Core.OpenVr;

/// <summary>
/// Manages SteamVR auto-launch manifest registration using the official OpenVR Applications API.
/// Mirrors VRDesktopHUB's movable-path strategy: discovers stale manifests from openvrpaths.vrpath/appconfig.json,
/// removes outdated moved paths, rewrites the manifest next to the current executable, waits for SteamVR indexing,
/// and preserves or updates auto-launch.
/// </summary>
public static class SteamVrAutoLaunchManager
{
    public const string ApplicationKey = "limelisest.steamvrdynamicres";
    public const string ManifestFileName = "steamvrdynamicres.vrmanifest";

    public static string GetCurrentExecutablePath()
    {
        var procPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(procPath) &&
            string.Equals(Path.GetFileName(procPath), "SteamVRDynamicRes.exe", StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetFullPath(procPath);
        }

        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "SteamVRDynamicRes.exe"));
    }

    public static string GetCurrentManifestPath() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ManifestFileName));

    public static string BuildManifestJson(string executablePath, bool startMinimized)
    {
        // Note: SteamVR requires "is_dashboard_overlay": true for any background/overlay app
        // to be eligible for SetApplicationAutoLaunch (otherwise SteamVR returns InvalidApplication).
        object appEntry = startMinimized
            ? new
            {
                app_key = ApplicationKey,
                launch_type = "binary",
                binary_path_windows = executablePath,
                arguments = "--minimized",
                is_dashboard_overlay = true,
                strings = new
                {
                    en_us = new
                    {
                        name = "SteamVR DynamicRes",
                        description = "Dynamic SteamVR render resolution controller driven by GPU occupancy"
                    },
                    zh_cn = new
                    {
                        name = "SteamVR 动态分辨率",
                        description = "根据显卡 3D 占用率自动调整 SteamVR 渲染分辨率"
                    }
                }
            }
            : new
            {
                app_key = ApplicationKey,
                launch_type = "binary",
                binary_path_windows = executablePath,
                is_dashboard_overlay = true,
                strings = new
                {
                    en_us = new
                    {
                        name = "SteamVR DynamicRes",
                        description = "Dynamic SteamVR render resolution controller driven by GPU occupancy"
                    },
                    zh_cn = new
                    {
                        name = "SteamVR 动态分辨率",
                        description = "根据显卡 3D 占用率自动调整 SteamVR 渲染分辨率"
                    }
                }
            };

        var payload = new
        {
            source = "builtin",
            applications = new[] { appEntry }
        };

        return JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>
    /// Writes the manifest file if missing or changed. Returns true if the file content changed on disk.
    /// </summary>
    public static bool WriteManifestFile(string manifestPath, string executablePath, bool startMinimized)
    {
        var content = BuildManifestJson(executablePath, startMinimized);
        if (File.Exists(manifestPath) && File.ReadAllText(manifestPath) == content)
        {
            return false;
        }

        var dir = Path.GetDirectoryName(manifestPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(manifestPath, content, new UTF8Encoding(false));
        return true;
    }

    /// <summary>
    /// Reads whether SteamVR currently has auto-launch enabled for this app.
    /// Requires an active OpenVR connection.
    /// </summary>
    public static bool TryGetAutoLaunchEnabled(out bool enabled)
    {
        enabled = false;
        var apps = OpenVR.Applications;
        if (apps == null) return false;
        if (!apps.IsApplicationInstalled(ApplicationKey)) return true;
        enabled = apps.GetApplicationAutoLaunch(ApplicationKey);
        return true;
    }

    /// <summary>
    /// Synchronizes the manifest path (repairing stale paths if the folder was moved)
    /// and optionally updates the auto-launch flag.
    /// Must be called when OpenVR is initialized.
    /// </summary>
    public static bool SyncRegistration(bool? desiredAutoLaunch, bool startMinimized, out bool resultingAutoLaunch, out string status)
    {
        resultingAutoLaunch = desiredAutoLaunch ?? false;
        var exePath = GetCurrentExecutablePath();
        var manifestPath = GetCurrentManifestPath();

        var apps = OpenVR.Applications;
        if (apps == null)
        {
            WriteManifestFile(manifestPath, exePath, startMinimized);
            status = AppStrings.Tr("Will sync once SteamVR connects", "待连接 SteamVR 后自动同步", "SteamVR 接続後に自動同期");
            return false;
        }

        var wasInstalled = apps.IsApplicationInstalled(ApplicationKey);
        var oldAuto = wasInstalled && apps.GetApplicationAutoLaunch(ApplicationKey);
        var targetAuto = desiredAutoLaunch ?? oldAuto;
        var previousExe = ReadRegisteredExecutable(apps);
        var staleManifests = FindStaleRegisteredManifests(manifestPath, previousExe);
        var manifestChanged = WriteManifestFile(manifestPath, exePath, startMinimized);

        // Also check whether SteamVR's live registration already treats this app as an overlay.
        var isOverlayPropErr = EVRApplicationError.None;
        var isRegisteredOverlay = wasInstalled &&
            apps.GetApplicationPropertyBool(ApplicationKey, EVRApplicationProperty.IsDashboardOverlay_Bool, ref isOverlayPropErr) &&
            isOverlayPropErr == EVRApplicationError.None;

        var needsReRegister =
            manifestChanged ||
            staleManifests.Count > 0 ||
            !wasInstalled ||
            !isRegisteredOverlay ||
            !string.Equals(previousExe, exePath, StringComparison.OrdinalIgnoreCase);

        try
        {
            foreach (var stale in staleManifests)
            {
                apps.RemoveApplicationManifest(stale);
            }

            if (needsReRegister)
            {
                if (apps.IsApplicationInstalled(ApplicationKey))
                {
                    apps.RemoveApplicationManifest(manifestPath);
                    for (var i = 0; i < 20 && apps.IsApplicationInstalled(ApplicationKey); i++)
                    {
                        Thread.Sleep(50);
                    }
                }

                WriteManifestFile(manifestPath, exePath, startMinimized);
                var addErr = apps.AddApplicationManifest(manifestPath, false);
                if (addErr != EVRApplicationError.None)
                {
                    status = AppStrings.Tr($"Manifest register failed: {addErr}", $"注册 SteamVR 清单失败: {addErr}", $"マニフェスト登録失敗: {addErr}");
                    return false;
                }

                // Wait briefly for vrserver to index the newly added manifest before setting auto-launch.
                for (var i = 0; i < 25; i++)
                {
                    if (apps.IsApplicationInstalled(ApplicationKey))
                    {
                        var regExe = ReadRegisteredExecutable(apps);
                        if (string.IsNullOrEmpty(regExe) ||
                            string.Equals(regExe, exePath, StringComparison.OrdinalIgnoreCase))
                        {
                            break;
                        }
                    }

                    Thread.Sleep(80);
                }
            }

            var setErr = EVRApplicationError.None;
            for (var attempt = 0; attempt < 5; attempt++)
            {
                setErr = apps.SetApplicationAutoLaunch(ApplicationKey, targetAuto);
                if (setErr == EVRApplicationError.None) break;
                Thread.Sleep(100);
            }

            if (setErr != EVRApplicationError.None)
            {
                status = AppStrings.Tr($"Auto-launch failed: {setErr}", $"设置跟随启动失败: {setErr}", $"自動起動設定失敗: {setErr}");
                return false;
            }

            for (var i = 0; i < 15 && apps.GetApplicationAutoLaunch(ApplicationKey) != targetAuto; i++)
            {
                Thread.Sleep(60);
            }

            resultingAutoLaunch = apps.GetApplicationAutoLaunch(ApplicationKey);
            status = staleManifests.Count > 0
                ? AppStrings.Tr(
                    resultingAutoLaunch ? "Path repaired (Enabled)" : "Path repaired (Disabled)",
                    resultingAutoLaunch ? "已修复移动后的启动路径 (已开启)" : "已修复移动后的启动路径 (未开启)",
                    resultingAutoLaunch ? "起動パスを自動修復 (有効)" : "起動パスを自動修復 (無効)")
                : AppStrings.Tr(
                    resultingAutoLaunch ? "Auto-launch enabled" : "Auto-launch disabled",
                    resultingAutoLaunch ? "已开启跟随 SteamVR 启动" : "已关闭跟随 SteamVR 启动",
                    resultingAutoLaunch ? "SteamVR 連動起動: 有効" : "SteamVR 連動起動: 無効");
            return true;
        }
        catch (Exception ex)
        {
            status = AppStrings.Tr($"Sync error: {ex.Message}", $"同步异常: {ex.Message}", $"同期エラー: {ex.Message}");
            return false;
        }
    }

    private static string ReadRegisteredExecutable(CVRApplications apps)
    {
        var err = EVRApplicationError.None;
        var sb = new StringBuilder(4096);
        apps.GetApplicationPropertyString(ApplicationKey, EVRApplicationProperty.BinaryPath_String, sb, (uint)sb.Capacity, ref err);
        return err == EVRApplicationError.None ? sb.ToString() : string.Empty;
    }

    /// <summary>
    /// Scans OpenVR's openvrpaths.vrpath -> appconfig.json to locate any old manifest paths left behind
    /// when the user moved this tool to a different directory.
    /// </summary>
    internal static List<string> FindStaleRegisteredManifests(string currentManifestFullPath, string previousRegisteredExe)
    {
        var stale = new List<string>();
        try
        {
            var registryPath = Environment.GetEnvironmentVariable("VR_PATHREG_OVERRIDE");
            if (string.IsNullOrWhiteSpace(registryPath))
            {
                registryPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "openvr",
                    "openvrpaths.vrpath");
            }

            if (!File.Exists(registryPath)) return stale;

            using var pathsDoc = JsonDocument.Parse(File.ReadAllText(registryPath));
            if (!pathsDoc.RootElement.TryGetProperty("config", out var configArr)) return stale;

            foreach (var cfgItem in configArr.EnumerateArray())
            {
                var cfgDir = cfgItem.GetString();
                if (string.IsNullOrWhiteSpace(cfgDir)) continue;

                var appConfigPath = Path.Combine(cfgDir, "appconfig.json");
                if (!File.Exists(appConfigPath)) continue;

                using var appDoc = JsonDocument.Parse(File.ReadAllText(appConfigPath));
                if (!appDoc.RootElement.TryGetProperty("manifest_paths", out var manifests)) continue;

                foreach (var entry in manifests.EnumerateArray())
                {
                    var candidate = entry.GetString();
                    if (string.IsNullOrWhiteSpace(candidate)) continue;

                    string normalizedCandidate;
                    try
                    {
                        normalizedCandidate = Path.GetFullPath(candidate);
                    }
                    catch
                    {
                        continue;
                    }

                    if (string.Equals(normalizedCandidate, currentManifestFullPath, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!string.Equals(Path.GetFileName(normalizedCandidate), ManifestFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var isOwn = IsOwnManifestFile(normalizedCandidate) ||
                                (!File.Exists(normalizedCandidate) &&
                                 !string.IsNullOrWhiteSpace(previousRegisteredExe) &&
                                 string.Equals(
                                     Path.GetDirectoryName(normalizedCandidate),
                                     Path.GetDirectoryName(Path.GetFullPath(previousRegisteredExe)),
                                     StringComparison.OrdinalIgnoreCase));

                    if (isOwn && !stale.Contains(candidate, StringComparer.OrdinalIgnoreCase))
                    {
                        stale.Add(candidate);
                    }
                }
            }
        }
        catch
        {
            // Ignore malformed external config files safely.
        }

        return stale;
    }

    private static bool IsOwnManifestFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("applications", out var apps)) return false;
            return apps.GetArrayLength() == 1 &&
                   apps[0].TryGetProperty("app_key", out var keyProp) &&
                   string.Equals(keyProp.GetString(), ApplicationKey, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
