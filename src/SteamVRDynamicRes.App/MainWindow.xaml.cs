using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SteamVRDynamicRes.App.Controls;
using SteamVRDynamicRes.Core.Engine;
using SteamVRDynamicRes.Core.Localization;
using SteamVRDynamicRes.Core.Models;
using SteamVRDynamicRes.Core.Monitoring;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace SteamVRDynamicRes.App;

public partial class MainWindow : Window
{
    private readonly DynamicResConfig _config;
    private readonly DynamicResolutionService _service;
    private IReadOnlyList<GpuAdapterInfo> _adapters = [];
    private NotifyIcon? _trayIcon;
    private ToolStripMenuItem? _trayShowItem;
    private ToolStripMenuItem? _trayToggleItem;
    private ToolStripMenuItem? _trayExitItem;

    private TelemetrySnapshot? _lastSnapshot;
    private SteamVrFrameSnapshot _lastVrSnapshot = SteamVrFrameSnapshot.Disconnected();
    private bool _hasCustomAutoLaunchHint;
    private bool _loadingUi;
    private bool _syncingAutoLaunchUi;

    private static readonly Brush DotConnected = Freeze(new SolidColorBrush(Color.FromRgb(74, 198, 128)));
    private static readonly Brush DotDisconnected = Freeze(new SolidColorBrush(Color.FromRgb(100, 110, 128)));

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    public MainWindow()
    {
        InitializeComponent();

        SourceInitialized += (_, _) => WindowThemeHelper.ApplyDarkTitleBar(this);

        _config = DynamicResConfig.Load();
        AppStrings.SetLanguage(_config.Language);

        PopulateAboutInfo();
        _service = new DynamicResolutionService(_config);
        _adapters = _service.AvailableAdapters;

        WireScrubControls();
        PopulateGpuSelectors();
        PopulateForm(_config);
        SetupTrayIcon();
        ApplyLocalization();

        _service.TelemetryUpdated += OnTelemetryUpdated;
        _service.AutoLaunchStateChanged += OnAutoLaunchStateChanged;
        _service.ExitRequested += OnServiceExitRequested;
        App.WakeWindowRequested += OnWakeWindowRequested;

        _service.Start();
        Loaded += OnWindowLoaded;
    }

    private void PopulateAboutInfo()
    {
        AboutTitleText.Text = AppBuildInfo.ProductName;
        AboutVersionText.Text = $"v{AppBuildInfo.Version}";
        AboutAuthorText.Text = AppBuildInfo.Author;
        AboutGitHubRun.Text = AppBuildInfo.GitHubUrl;
        AboutBuildTimeText.Text = AppBuildInfo.BuildTime;
    }

    private void ApplyLocalization()
    {
        static string T(string en, string zh, string ja) => AppStrings.Tr(en, zh, ja);

        // Left info panel
        EnabledCheck.Content = T("Auto Scale", "自动调节", "自動調整");
        CurrentResLabel.Text = T("Resolution", "当前分辨率", "現在の解像度");
        FpsRowLabel.Text = T("FPS", "帧率", "FPS");
        VramRowLabel.Text = T("VRAM", "显存", "VRAM");
        GpuRowLabel.Text = T("GPU", "显卡", "GPU");
        RestoreButton.Content = T("Restore", "还原", "復元");
        ChartResLegendText.Text = T("Res", "分辨率", "解像度");

        // Right mode tabs & parameters
        SimpleModeTab.Content = T("Simple", "简化", "シンプル");
        AdvancedModeTab.Content = T("Advanced", "高级", "詳細");
        ScrubHintText.Text = T("Drag · Click to type", "拖动调值 · 点击输入", "ドラッグ · クリック入力");

        TargetFpsBox.Label = T("Target FPS", "目标帧率", "目標フレームレート");
        TriggerDownBox.Label = T("Scale-Down Trigger", "降档阈值", "低下開始しきい値");
        StopDownBox.Label = T("Scale-Down Stop", "停降阈值", "低下停止しきい値");
        TriggerUpBox.Label = T("Scale-Up Trigger", "回升阈值", "復帰開始しきい値");
        MinResBox.Label = T("Min Resolution", "最低分辨率", "最小解像度");
        MaxResBox.Label = T("Max Resolution", "最高分辨率", "最大解像度");

        AdvancedSectionHeader.Text = T("Pacing & Steps", "节奏与步长", "タイミングとステップ");
        StopUpBox.Label = T("Scale-Up Stop", "停升阈值", "復帰停止しきい値");
        DownHoldBox.Label = T("Down Hold", "降档等待", "低下待機時間");
        UpHoldBox.Label = T("Up Hold", "回升等待", "復帰待機時間");
        HeavyStepBox.Label = T("Heavy Step Down", "重载步长", "高負荷ステップ");
        LightStepBox.Label = T("Light Step Down", "轻载步长", "軽負荷ステップ");
        UpStepBox.Label = T("Step Up", "回升步长", "復帰ステップ");
        CooldownBox.Label = T("Cooldown", "切换冷却", "切替クールダウン");
        UpIntervalBox.Label = T("Up Interval", "回升间隔", "復帰間隔");
        SampleWindowBox.Label = T("Sample Window", "平滑窗口", "平滑化ウィンドウ");

        TrayButtonText.Text = T("Tray", "托盘", "トレイ");
        TrayButton.ToolTip = T("Hide to system tray", "隐藏到系统托盘", "タスクトレイに隠す");
        SettingsButtonText.Text = T("Settings", "设置", "設定");

        // Settings dialog tabs & labels
        SettingsGeneralTab.Content = T("Settings", "设置", "設定");
        SettingsAboutTab.Content = T("About", "说明", "情報");

        SettingsGeneralSectionLabel.Text = T("General & Hardware", "界面与硬件", "一般とハードウェア");
        LanguageLabel.Text = T("Language", "语言", "言語");
        LangAutoItem.Content = T("Auto (System)", "自动 (跟随系统)", "自動 (システム言語)");
        SettingsGpuLabel.Text = T("Target GPU", "目标显卡", "対象 GPU");
        SettingsMonitorModeLabel.Text = T("Detection", "检测方式", "検出方式");
        ModeAutoItem.Content = T("Auto (NVML / ADLX / Generic)", "自动 (按显卡选 NVML / ADLX / 通用)", "自動 (NVML / ADLX / 汎用)");
        ModeNvmlItem.Content = "NVIDIA (NVML)";
        ModeAdlxItem.Content = "AMD (ADLX)";
        ModeGenericItem.Content = T("Universal (Windows PDH)", "通用 (Windows PDH)", "汎用 (Windows PDH)");

        SettingsAppFilterLabel.Text = T("App Filter", "应用过滤", "アプリフィルタ");
        AppFilterBox.ToolTip = T(
            "Leave empty for all VR apps; e.g. enter 438100 for VRChat only",
            "留空对所有 VR 游戏生效；例如填 438100 仅对 VRChat 生效",
            "空欄で全 VR アプリ対象（例：VRChat のみなら 438100）");

        SettingsSteamVrSectionLabel.Text = T("SteamVR Integration", "SteamVR 联动", "SteamVR 連動");
        if (!_hasCustomAutoLaunchHint)
        {
            AutoLaunchHintText.Text = T("Auto-repairs path if moved", "移动目录后自动更新路径", "フォルダ移動時も自動修復");
        }
        SteamVrAutoLaunchCheck.Content = T("Auto-launch with SteamVR", "跟随 SteamVR 自动启动", "SteamVR 連動自動起動");
        StartMinimizedCheck.Content = T("Start minimized to tray", "随 SteamVR 启动时隐藏到托盘", "連動起動時にトレイへ最小化");
        ExitWithSteamVrCheck.Content = T("Exit when SteamVR closes", "跟随 SteamVR 退出自动关闭", "SteamVR 終了時に自動終了");

        SettingsProtectionSectionLabel.Text = T("Scaling & Protection", "调节与保护", "制御と保護");
        LowClockGuardCheck.Content = T("Low-clock guard (NVML)", "防低频误降 (NVML)", "低クロック誤判定防止 (NVML)");
        CircuitBreakerCheck.Content = T("Rollback on no FPS gain", "无帧数收益自动回弹画质", "FPS 改善なし時の自動ロールバック");
        LoadingResetCheck.Content = T("Reset max resolution on map load", "切图后恢复最高分辨率", "ロード完了後に最大解像度へ戻す");
        OnlyWhenAppRunningCheck.Content = T("Active only in VR apps", "仅在游戏运行时生效", "VR アプリ実行中のみ有効");
        RestoreOnExitCheck.Content = T("Restore original resolution on exit", "退出时还原 SteamVR 原分辨率", "終了時に元の解像度を復元");
        ResetDefaultsButton.Content = T("Reset Defaults", "恢复默认参数", "初期値に戻す");

        // About tab
        AboutSubtitleText.Text = T(
            "Dynamic SteamVR render resolution by GPU 3D occupancy",
            "按显卡 3D 占用动态调节 SteamVR 分辨率",
            "GPU 3D 使用率に応じて SteamVR 解像度を自動制御");
        AboutAuthorLabel.Text = T("Author", "作者", "作者");
        AboutBuildTimeLabel.Text = T("Build Time", "编译时间", "ビルド日時");
        AboutGpuSupportLabel.Text = T("GPU Support", "显卡支持", "対応 GPU");
        AboutGpuSupportText.Text = T(
            "NVIDIA NVML · AMD ADLX · Windows PDH",
            "NVIDIA NVML · AMD ADLX · Windows PDH 通用",
            "NVIDIA NVML · AMD ADLX · Windows PDH 汎用");
        AboutGuideHeader.Text = T("Guide", "使用说明", "使い方");
        AboutGuideLine1.Text = T(
            "• Steps down resolution when GPU stays above trigger; rolls back automatically if no FPS gain is achieved.",
            "• 超过降档阈值持续下调分辨率，降至停降阈值或达到目标帧率即停；无帧数收益时自动回弹保画质。",
            "• GPU 使用率がしきい値を超え続けると解像度を下げ、FPS 改善がない場合は自動で元の高解像度へ戻します。");
        AboutGuideLine2.Text = T(
            "• Drag left/right on any parameter bar (Shift = fine); single-click to type a number directly.",
            "• 数值条支持按住左右拖动（Shift 微调），直接点击即可输入数字。",
            "• パラメータバーは左右ドラッグで調整（Shift で微調整）、クリックで数値入力できます。");
        AboutGuideLine3.Text = T(
            "• Auto-launch uses dynamic OpenVR manifest sync and automatically fixes the path if you move the folder.",
            "• 跟随 SteamVR 启动采用动态清单同步，移动程序目录后会自动修正启动路径。",
            "• SteamVR 連動起動は動的マニフェスト同期を採用し、フォルダ移動後も自動でパスを修復します。");

        // System tray menu
        if (_trayShowItem != null) _trayShowItem.Text = T("Show Window", "显示窗口", "ウィンドウを表示");
        if (_trayToggleItem != null) _trayToggleItem.Text = T("Toggle Auto Scale", "开关自动调节", "自動調整の切替");
        if (_trayExitItem != null) _trayExitItem.Text = T("Exit", "退出", "終了");

        // Refresh ComboBox visual text & current telemetry strings immediately
        ForceRefreshComboSelection(LanguageCombo);
        ForceRefreshComboSelection(MonitorModeCombo);
        if (_lastSnapshot != null)
        {
            RenderTelemetrySnapshot(_lastSnapshot);
        }
        else
        {
            VrStatusText.Text = T("Waiting for SteamVR", "等待 SteamVR", "SteamVR 待機中");
            AppText.Text = T("No active VR app", "无运行中的 VR 应用", "実行中の VR アプリなし");
        }
    }

    private void ForceRefreshComboSelection(System.Windows.Controls.ComboBox combo)
    {
        var idx = combo.SelectedIndex;
        if (idx < 0) return;
        var prev = _loadingUi;
        _loadingUi = true;
        try
        {
            combo.SelectedIndex = -1;
            combo.SelectedIndex = idx;
        }
        finally
        {
            _loadingUi = prev;
        }
    }

    private void PopulateGpuSelectors()
    {
        _loadingUi = true;
        try
        {
            HomeGpuCombo.Items.Clear();
            SettingsGpuCombo.Items.Clear();

            if (_adapters.Count == 0)
            {
                var label = AppStrings.Tr("Default GPU", "默认显卡", "既定の GPU");
                HomeGpuCombo.Items.Add(new ComboBoxItem { Content = label, Tag = string.Empty });
                SettingsGpuCombo.Items.Add(new ComboBoxItem { Content = label, Tag = string.Empty });
                HomeGpuCombo.SelectedIndex = 0;
                SettingsGpuCombo.SelectedIndex = 0;
                return;
            }

            foreach (var adapter in _adapters)
            {
                var label = FormatAdapterDisplayName(adapter);
                HomeGpuCombo.Items.Add(new ComboBoxItem { Content = label, Tag = adapter.LuidToken });
                SettingsGpuCombo.Items.Add(new ComboBoxItem { Content = label, Tag = adapter.LuidToken });
            }
        }
        finally
        {
            _loadingUi = false;
        }
    }

    private static string FormatAdapterDisplayName(GpuAdapterInfo adapter)
    {
        var shortName = ShortenGpuName(adapter.Name);
        if (adapter.DedicatedVramTotalMb >= 1024)
        {
            return $"{shortName} ({Math.Round(adapter.DedicatedVramTotalMb / 1024.0):0} GB)";
        }

        return shortName;
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        var args = Environment.GetCommandLineArgs();
        string? shotPath = null;
        string mode = "simple";
        string? langOverride = null;
        var startMinimized = false;

        for (var i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--minimized", StringComparison.OrdinalIgnoreCase))
            {
                startMinimized = true;
            }
            else if (i + 1 < args.Length && string.Equals(args[i], "--screenshot", StringComparison.OrdinalIgnoreCase))
            {
                shotPath = args[i + 1];
            }
            else if (i + 1 < args.Length && string.Equals(args[i], "--screenshot-mode", StringComparison.OrdinalIgnoreCase))
            {
                mode = args[i + 1];
            }
            else if (i + 1 < args.Length && string.Equals(args[i], "--screenshot-lang", StringComparison.OrdinalIgnoreCase))
            {
                langOverride = args[i + 1];
            }
        }

        if (startMinimized && string.IsNullOrEmpty(shotPath))
        {
            Hide();
            return;
        }

        if (string.IsNullOrEmpty(shotPath)) return;

        if (!string.IsNullOrEmpty(langOverride))
        {
            var forced = langOverride.ToLowerInvariant() switch
            {
                "en" => AppLanguage.En,
                "zh" or "zh-cn" => AppLanguage.ZhCn,
                "ja" or "jp" => AppLanguage.Ja,
                _ => AppLanguage.Auto
            };
            AppStrings.SetLanguage(forced);
            SelectComboByTag(LanguageCombo, forced.ToString());
            ApplyLocalization();
        }

        await Task.Delay(1400);
        switch (mode.ToLowerInvariant())
        {
            case "advanced":
                AdvancedModeTab.IsChecked = true;
                break;
            case "settings":
                OpenSettings(aboutTab: false);
                break;
            case "about":
                OpenSettings(aboutTab: true);
                break;
            default:
                SimpleModeTab.IsChecked = true;
                break;
        }

        await Task.Delay(200);
        RenderWindowToPng(shotPath);
        Close();
    }

    private void RenderWindowToPng(string outPath)
    {
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        var root = (FrameworkElement)Content;
        var w = Math.Max(1, (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX));
        var h = Math.Max(1, (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY));
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            var vb = new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
            dc.DrawRectangle(vb, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        }

        var rtb = new RenderTargetBitmap(w, h, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        rtb.Render(dv);

        var dir = Path.GetDirectoryName(outPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(outPath);
        encoder.Save(fs);
    }

    private void WireScrubControls()
    {
        ScrubNumberBox[] boxes =
        [
            TargetFpsBox, TriggerDownBox, StopDownBox, TriggerUpBox, MinResBox, MaxResBox,
            StopUpBox, DownHoldBox, UpHoldBox, HeavyStepBox, LightStepBox, UpStepBox,
            CooldownBox, UpIntervalBox, SampleWindowBox
        ];

        foreach (var box in boxes)
        {
            box.ValueCommitted += _ => ApplyAndSaveFromUi();
        }

        MinResBox.ValuePreviewChanged += _ => RefreshResolutionPixelAnnotations();
        MaxResBox.ValuePreviewChanged += _ => RefreshResolutionPixelAnnotations();
    }

    private void SetupTrayIcon()
    {
        var menu = new ContextMenuStrip();
        _trayShowItem = new ToolStripMenuItem("Show Window", null, (_, _) => Dispatcher.Invoke(RestoreFromTray));
        _trayToggleItem = new ToolStripMenuItem("Toggle Auto Scale", null, (_, _) => Dispatcher.Invoke(() =>
        {
            EnabledCheck.IsChecked = !(EnabledCheck.IsChecked ?? false);
        }));
        _trayExitItem = new ToolStripMenuItem("Exit", null, (_, _) => Dispatcher.Invoke(Close));

        menu.Items.Add(_trayShowItem);
        menu.Items.Add(_trayToggleItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_trayExitItem);

        _trayIcon = new NotifyIcon
        {
            Icon = LoadTrayIcon(),
            Text = "SteamVR DynamicRes",
            Visible = true,
            ContextMenuStrip = menu
        };
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(RestoreFromTray);
    }

    private static Icon LoadTrayIcon()
    {
        try
        {
            var streamInfo = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (streamInfo?.Stream != null)
            {
                using var stream = streamInfo.Stream;
                return new Icon(stream, new System.Drawing.Size(32, 32));
            }
        }
        catch
        {
            // Fall back to default icon if resource fails.
        }

        return SystemIcons.Application;
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        App.WakeWindowRequested -= OnWakeWindowRequested;
        _service.TelemetryUpdated -= OnTelemetryUpdated;
        _service.AutoLaunchStateChanged -= OnAutoLaunchStateChanged;
        _service.ExitRequested -= OnServiceExitRequested;
        _service.Dispose();

        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        System.Windows.Application.Current?.Shutdown();
    }

    private void OnWakeWindowRequested()
    {
        Dispatcher.BeginInvoke(RestoreFromTray);
    }

    private void PopulateForm(DynamicResConfig cfg)
    {
        _loadingUi = true;
        try
        {
            EnabledCheck.IsChecked = cfg.Enabled;
            SimpleModeTab.IsChecked = !cfg.IsAdvancedMode;
            AdvancedModeTab.IsChecked = cfg.IsAdvancedMode;
            AdvancedParamsPanel.Visibility = cfg.IsAdvancedMode ? Visibility.Visible : Visibility.Collapsed;

            TargetFpsBox.Value = cfg.TargetFps;
            TriggerDownBox.Value = cfg.ScaleDownTriggerGpuPercent;
            StopDownBox.Value = cfg.ScaleDownStopGpuPercent;
            TriggerUpBox.Value = cfg.ScaleUpTriggerGpuPercent;
            MinResBox.Value = cfg.MinResolutionPercent;
            MaxResBox.Value = cfg.MaxResolutionPercent;

            StopUpBox.Value = cfg.ScaleUpStopGpuPercent;
            DownHoldBox.Value = cfg.ScaleDownHoldSeconds;
            UpHoldBox.Value = cfg.ScaleUpHoldSeconds;
            HeavyStepBox.Value = cfg.HeavyLoadStepDownPercent;
            LightStepBox.Value = cfg.LightLoadStepDownPercent;
            UpStepBox.Value = cfg.StepUpPercent;
            CooldownBox.Value = cfg.CooldownSeconds;
            UpIntervalBox.Value = cfg.ScaleUpIntervalSeconds;
            SampleWindowBox.Value = cfg.SampleWindowSeconds;

            AppFilterBox.Text = cfg.TargetAppFilter;
            StartMinimizedCheck.IsChecked = cfg.StartMinimizedWithSteamVr;
            ExitWithSteamVrCheck.IsChecked = cfg.ExitWithSteamVr;
            LowClockGuardCheck.IsChecked = cfg.EnableLowClockGuard;
            CircuitBreakerCheck.IsChecked = cfg.EnableStallCircuitBreaker;
            LoadingResetCheck.IsChecked = cfg.EnableSceneLoadingReset;
            OnlyWhenAppRunningCheck.IsChecked = cfg.OnlyWhenSceneAppRunning;
            RestoreOnExitCheck.IsChecked = cfg.RestoreOriginalOnExit;

            SelectGpuComboByConfig(HomeGpuCombo, cfg);
            SelectGpuComboByConfig(SettingsGpuCombo, cfg);
            SelectComboByTag(LanguageCombo, cfg.Language.ToString());
            SelectComboByTag(MonitorModeCombo, cfg.GpuMonitorMode.ToString());

            TrendChart.SetThresholds(
                cfg.ScaleDownTriggerGpuPercent,
                cfg.ScaleDownStopGpuPercent,
                cfg.ScaleUpTriggerGpuPercent);

            RefreshResolutionPixelAnnotations();
        }
        finally
        {
            _loadingUi = false;
        }
    }

    private void SelectComboByTag(System.Windows.Controls.ComboBox combo, string tag)
    {
        var prev = _loadingUi;
        _loadingUi = true;
        try
        {
            foreach (ComboBoxItem item in combo.Items)
            {
                if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedItem = item;
                    return;
                }
            }
        }
        finally
        {
            _loadingUi = prev;
        }
    }

    private void SelectGpuComboByConfig(System.Windows.Controls.ComboBox combo, DynamicResConfig cfg)
    {
        if (combo.Items.Count == 0) return;

        if (!string.IsNullOrWhiteSpace(cfg.SelectedGpuLuid))
        {
            for (var i = 0; i < combo.Items.Count; i++)
            {
                if (combo.Items[i] is ComboBoxItem item &&
                    string.Equals(item.Tag?.ToString(), cfg.SelectedGpuLuid, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
        }

        combo.SelectedIndex = Math.Clamp(cfg.GpuIndex, 0, combo.Items.Count - 1);
    }

    private void RefreshResolutionPixelAnnotations()
    {
        MinResBox.ExtraText = FormatPixelSuffix((int)Math.Round(MinResBox.Value));
        MaxResBox.ExtraText = FormatPixelSuffix((int)Math.Round(MaxResBox.Value));
    }

    private string FormatPixelSuffix(int percent)
    {
        var est = _lastVrSnapshot.EstimateResolutionForPercent(percent);
        return est is (int w, int h) ? $"· {w}*{h}" : string.Empty;
    }

    private void ApplyAndSaveFromUi()
    {
        if (_loadingUi || _service == null) return;

        var cfg = _service.GetConfigSnapshot();
        cfg.Enabled = EnabledCheck.IsChecked ?? true;
        cfg.IsAdvancedMode = AdvancedModeTab.IsChecked ?? false;

        if (LanguageCombo.SelectedItem is ComboBoxItem langItem &&
            Enum.TryParse<AppLanguage>(langItem.Tag?.ToString(), out var lang))
        {
            cfg.Language = lang;
            AppStrings.SetLanguage(lang);
        }

        cfg.TargetFps = TargetFpsBox.Value;
        cfg.ScaleDownTriggerGpuPercent = TriggerDownBox.Value;
        cfg.ScaleDownStopGpuPercent = StopDownBox.Value;
        cfg.ScaleUpTriggerGpuPercent = TriggerUpBox.Value;
        cfg.MinResolutionPercent = (int)Math.Round(MinResBox.Value);
        cfg.MaxResolutionPercent = (int)Math.Round(MaxResBox.Value);

        cfg.ScaleUpStopGpuPercent = StopUpBox.Value;
        cfg.ScaleDownHoldSeconds = DownHoldBox.Value;
        cfg.ScaleUpHoldSeconds = UpHoldBox.Value;
        cfg.HeavyLoadStepDownPercent = (int)Math.Round(HeavyStepBox.Value);
        cfg.LightLoadStepDownPercent = (int)Math.Round(LightStepBox.Value);
        cfg.StepUpPercent = (int)Math.Round(UpStepBox.Value);
        cfg.CooldownSeconds = CooldownBox.Value;
        cfg.ScaleUpIntervalSeconds = UpIntervalBox.Value;
        cfg.SampleWindowSeconds = SampleWindowBox.Value;

        if (HomeGpuCombo.SelectedItem is ComboBoxItem gpuItem)
        {
            cfg.SelectedGpuLuid = gpuItem.Tag?.ToString() ?? string.Empty;
            cfg.GpuIndex = Math.Max(0, HomeGpuCombo.SelectedIndex);
        }

        cfg.TargetAppFilter = AppFilterBox.Text?.Trim() ?? string.Empty;
        cfg.StartMinimizedWithSteamVr = StartMinimizedCheck.IsChecked ?? true;
        cfg.ExitWithSteamVr = ExitWithSteamVrCheck.IsChecked ?? true;
        cfg.EnableLowClockGuard = LowClockGuardCheck.IsChecked ?? true;
        cfg.EnableStallCircuitBreaker = CircuitBreakerCheck.IsChecked ?? true;
        cfg.EnableSceneLoadingReset = LoadingResetCheck.IsChecked ?? true;
        cfg.OnlyWhenSceneAppRunning = OnlyWhenAppRunningCheck.IsChecked ?? true;
        cfg.RestoreOriginalOnExit = RestoreOnExitCheck.IsChecked ?? true;

        if (MonitorModeCombo.SelectedItem is ComboBoxItem selected &&
            Enum.TryParse<GpuMonitorMode>(selected.Tag?.ToString(), out var mode))
        {
            cfg.GpuMonitorMode = mode;
        }

        cfg.Sanitize();
        cfg.Save();
        _service.UpdateConfig(cfg);
        PopulateForm(cfg);
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || _service == null) return;
        _hasCustomAutoLaunchHint = false;
        ApplyAndSaveFromUi();
        ApplyLocalization();
    }

    private void OnHomeGpuChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        _loadingUi = true;
        SettingsGpuCombo.SelectedIndex = HomeGpuCombo.SelectedIndex;
        _loadingUi = false;
        ApplyAndSaveFromUi();
    }

    private void OnSettingsGpuChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        _loadingUi = true;
        HomeGpuCombo.SelectedIndex = SettingsGpuCombo.SelectedIndex;
        _loadingUi = false;
        ApplyAndSaveFromUi();
    }

    private void OnSteamVrAutoLaunchChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingUi || _syncingAutoLaunchUi || _service == null) return;
        var desired = SteamVrAutoLaunchCheck.IsChecked ?? false;

        // When enabling auto-launch with SteamVR, automatically ensure "Exit when SteamVR closes"
        // is enabled so the app never stays lingering in tray and blocks SteamVR's next launch.
        if (desired && !(ExitWithSteamVrCheck.IsChecked ?? false))
        {
            ExitWithSteamVrCheck.IsChecked = true;
        }

        _hasCustomAutoLaunchHint = true;
        AutoLaunchHintText.Text = AppStrings.Tr("Syncing SteamVR...", "正在同步 SteamVR...", "SteamVR 同期中...");
        _ = Task.Run(() => _service.TrySetSteamVrAutoLaunch(desired, out _));
    }

    private void OnAutoLaunchStateChanged(bool enabled, string status)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _syncingAutoLaunchUi = true;
            try
            {
                SteamVrAutoLaunchCheck.IsChecked = enabled;
                if (!string.IsNullOrWhiteSpace(status))
                {
                    _hasCustomAutoLaunchHint = true;
                    AutoLaunchHintText.Text = status;
                }
            }
            finally
            {
                _syncingAutoLaunchUi = false;
            }
        });
    }

    private void OnServiceExitRequested()
    {
        Dispatcher.BeginInvoke(Close);
    }

    private void OnModeTabChanged(object sender, RoutedEventArgs e)
    {
        if (AdvancedParamsPanel == null) return;
        AdvancedParamsPanel.Visibility = (AdvancedModeTab.IsChecked ?? false)
            ? Visibility.Visible
            : Visibility.Collapsed;
        ApplyAndSaveFromUi();
    }

    private void OnSettingsTabChanged(object sender, RoutedEventArgs e)
    {
        if (SettingsGeneralView == null || SettingsAboutView == null) return;
        var isAbout = SettingsAboutTab.IsChecked ?? false;
        SettingsGeneralView.Visibility = isAbout ? Visibility.Collapsed : Visibility.Visible;
        SettingsAboutView.Visibility = isAbout ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenSettings(bool aboutTab)
    {
        SettingsGeneralTab.IsChecked = !aboutTab;
        SettingsAboutTab.IsChecked = aboutTab;
        SettingsGeneralView.Visibility = aboutTab ? Visibility.Collapsed : Visibility.Visible;
        SettingsAboutView.Visibility = aboutTab ? Visibility.Visible : Visibility.Collapsed;
        SettingsOverlay.Visibility = Visibility.Visible;
    }

    private void OnOpenSettingsClick(object sender, RoutedEventArgs e) => OpenSettings(aboutTab: false);

    private void OnCloseSettingsClick(object sender, RoutedEventArgs e) => SettingsOverlay.Visibility = Visibility.Collapsed;

    private void OnOverlayBackdropClick(object sender, MouseButtonEventArgs e) => SettingsOverlay.Visibility = Visibility.Collapsed;

    private void OnSettingsDialogClick(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && SettingsOverlay.Visibility == Visibility.Visible)
        {
            SettingsOverlay.Visibility = Visibility.Collapsed;
            e.Handled = true;
        }
    }

    private void OnGitHubLinkClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(AppBuildInfo.GitHubUrl) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell launch error.
        }
    }

    private void OnConfigControlChanged(object sender, RoutedEventArgs e) => ApplyAndSaveFromUi();

    private void OnMonitorModeChanged(object sender, SelectionChangedEventArgs e) => ApplyAndSaveFromUi();

    private void OnAppFilterCommit(object sender, RoutedEventArgs e) => ApplyAndSaveFromUi();

    private void OnAppFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyAndSaveFromUi();
            Keyboard.ClearFocus();
        }
    }

    private void OnResetDefaultsClick(object sender, RoutedEventArgs e)
    {
        var keepAdvanced = AdvancedModeTab.IsChecked ?? false;
        var keepLang = AppStrings.ConfiguredLanguage;
        var defaults = new DynamicResConfig { IsAdvancedMode = keepAdvanced, Language = keepLang };
        defaults.Sanitize();
        defaults.Save();
        _service.UpdateConfig(defaults);
        PopulateForm(defaults);
    }

    private void OnSet100Click(object sender, RoutedEventArgs e) => _service.TrySetManualResolution(100, out _);

    private void OnRestoreOriginalClick(object sender, RoutedEventArgs e) => _service.TryRestoreOriginalResolution(out _);

    private void OnHideToTrayClick(object sender, RoutedEventArgs e) => Hide();

    private void OnTelemetryUpdated(TelemetrySnapshot snap)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _lastSnapshot = snap;
            _lastVrSnapshot = snap.SteamVr;
            RenderTelemetrySnapshot(snap);
            TrendChart.PushSample(snap.SmoothedGpuPercent, snap.CurrentResolutionPercent);
        });
    }

    private void RenderTelemetrySnapshot(TelemetrySnapshot snap)
    {
        static string T(string en, string zh, string ja) => AppStrings.Tr(en, zh, ja);

        VrDot.Fill = snap.SteamVr.Connected ? DotConnected : DotDisconnected;
        VrStatusText.Text = snap.SteamVr.Connected
            ? T("SteamVR Connected", "SteamVR 已连接", "SteamVR 接続中")
            : T("Waiting for SteamVR", "等待 SteamVR", "SteamVR 待機中");
        StateText.Text = snap.SteamVr.Connected ? $"· {snap.StatusReason}" : string.Empty;

        if (snap.SteamVr.Connected)
        {
            ResPercentText.Text = $"{snap.CurrentResolutionPercent}%";
            ResPixelsText.Text = snap.SteamVr.HasRenderSize
                ? $"· {snap.SteamVr.RenderWidth}*{snap.SteamVr.RenderHeight}"
                : string.Empty;
        }
        else
        {
            ResPercentText.Text = "-- %";
            ResPixelsText.Text = string.Empty;
        }

        ResBackupText.Text = snap.OriginalResolutionPercent is int orig
            ? T($"Orig {orig}%", $"原始 {orig}%", $"元 {orig}%")
            : string.Empty;

        if (snap.Gpu.Available)
        {
            GpuPercentText.Text = $"{snap.SmoothedGpuPercent:0}%";
            var srcLabel = AppStrings.SourceDisplayName(snap.Gpu.SourceName);
            MonitorSourceBadge.Text = T($"Source: {srcLabel}", $"检测: {srcLabel}", $"検出: {srcLabel}");

            VramText.Text = snap.Gpu.VramTotalMb > 0
                ? $"{snap.Gpu.VramUsedMb / 1024.0:0.0} / {snap.Gpu.VramTotalMb / 1024.0:0.0} GB"
                : (snap.Gpu.VramUsedMb > 0 ? $"{snap.Gpu.VramUsedMb / 1024.0:0.0} GB" : "--");

            PowerClockSubText.Text = FormatClockAndPower(snap.Gpu);
        }
        else
        {
            GpuPercentText.Text = "-- %";
            MonitorSourceBadge.Text = T("Source: N/A", "检测: 不可用", "検出: 不可");
            VramText.Text = "--";
            PowerClockSubText.Text = string.Empty;
        }

        FpsText.Text = snap.SteamVr.Connected ? $"{snap.SteamVr.AppFps:0} FPS" : "--";
        FrameTimeSubText.Text = snap.SteamVr.Connected
            ? $"G {snap.SteamVr.GpuFrameTimeMs:0.0}ms / C {snap.SteamVr.CpuFrameTimeMs:0.0}ms"
            : string.Empty;

        AppText.Text = snap.SteamVr.HasSceneApp
            ? snap.SteamVr.SceneAppKey
            : T("No active VR app", "无运行中的 VR 应用", "実行中の VR アプリなし");
        LastActionText.Text = snap.LastActionMessage ?? string.Empty;

        RefreshResolutionPixelAnnotations();

        if (_trayIcon != null)
        {
            var tip = snap.SteamVr.Connected
                ? T(
                    $"GPU {snap.SmoothedGpuPercent:0}% | Res {snap.CurrentResolutionPercent}% | {snap.SteamVr.AppFps:0} FPS",
                    $"GPU {snap.SmoothedGpuPercent:0}% | 分辨率 {snap.CurrentResolutionPercent}% | {snap.SteamVr.AppFps:0} FPS",
                    $"GPU {snap.SmoothedGpuPercent:0}% | 解像度 {snap.CurrentResolutionPercent}% | {snap.SteamVr.AppFps:0} FPS")
                : T(
                    $"GPU {snap.SmoothedGpuPercent:0}% | Waiting for SteamVR",
                    $"GPU {snap.SmoothedGpuPercent:0}% | 等待 SteamVR",
                    $"GPU {snap.SmoothedGpuPercent:0}% | SteamVR 待機中");
            _trayIcon.Text = tip.Length > 63 ? tip[..63] : tip;
        }
    }

    private static string FormatClockAndPower(GpuMetrics gpu)
    {
        if (gpu.GraphicsClockMhz > 0 && gpu.PowerDrawWatts > 0.1)
        {
            return $"{gpu.GraphicsClockMhz} MHz · {gpu.PowerDrawWatts:0} W";
        }
        if (gpu.GraphicsClockMhz > 0)
        {
            return $"{gpu.GraphicsClockMhz} MHz";
        }
        if (gpu.PowerDrawWatts > 0.1)
        {
            return $"{gpu.PowerDrawWatts:0} W";
        }
        return string.Empty;
    }

    private static string ShortenGpuName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        return name
            .Replace("NVIDIA GeForce ", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("AMD Radeon(TM) ", "Radeon ", StringComparison.OrdinalIgnoreCase)
            .Replace("AMD Radeon ", "Radeon ", StringComparison.OrdinalIgnoreCase)
            .Trim();
    }
}
