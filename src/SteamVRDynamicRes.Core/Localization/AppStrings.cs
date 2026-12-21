using System.Globalization;

namespace SteamVRDynamicRes.Core.Localization;

public enum AppLanguage
{
    Auto = 0,
    En = 1,
    ZhCn = 2,
    Ja = 3
}

/// <summary>
/// Zero-dependency trilingual localization table (English / Simplified Chinese / Japanese)
/// shared across both Core telemetry/controller messages and the WPF UI.
/// </summary>
public static class AppStrings
{
    private static volatile AppLanguage _configuredLanguage = AppLanguage.Auto;

    public static AppLanguage ConfiguredLanguage => _configuredLanguage;

    public static AppLanguage EffectiveLanguage => ResolveLanguage(_configuredLanguage);

    public static void SetLanguage(AppLanguage language)
    {
        _configuredLanguage = language;
    }

    public static AppLanguage ResolveLanguage(AppLanguage configured)
    {
        if (configured != AppLanguage.Auto) return configured;

        var ui = CultureInfo.CurrentUICulture.Name;
        if (ui.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return AppLanguage.ZhCn;
        if (ui.StartsWith("ja", StringComparison.OrdinalIgnoreCase)) return AppLanguage.Ja;
        return AppLanguage.En;
    }

    public static string Tr(string en, string zh, string ja) => EffectiveLanguage switch
    {
        AppLanguage.ZhCn => zh,
        AppLanguage.Ja => ja,
        _ => en
    };

    public static string SourceDisplayName(string rawSource) => rawSource switch
    {
        "WindowsPDH" or "通用(PDH)" => Tr("Generic (PDH)", "通用(PDH)", "汎用(PDH)"),
        "NVML" => "NVML",
        "AMD ADLX" => "AMD ADLX",
        _ => rawSource
    };
}
