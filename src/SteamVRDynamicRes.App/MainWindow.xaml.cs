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
    private SteamVrFrameSnapshot _lastVrSnapshot = SteamVrFrameSnapshot.Disconnected();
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

        PopulateAboutInfo();
        _config = DynamicResConfig.Load();
        _service = new DynamicResolutionService(_config);
        _adapters = _service.AvailableAdapters;

        WireScrubControls();
        PopulateGpuSelectors();
        PopulateForm(_config);

        _service.TelemetryUpdated += OnTelemetryUpdated;
        _service.AutoLaunchStateChanged += OnAutoLaunchStateChanged;
        _service.ExitRequested += OnServiceExitRequested;

        SetupTrayIcon();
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

    private void PopulateGpuSelectors()
    {
        _loadingUi = true;
        try
        {
            HomeGpuCombo.Items.Clear();
            SettingsGpuCombo.Items.Clear();

            if (_adapters.Count == 0)
            {
                var emptyHome = new ComboBoxItem { Content = "默认显卡", Tag = string.Empty };
                var emptySettings = new ComboBoxItem { Content = "默认显卡", Tag = string.Empty };
                HomeGpuCombo.Items.Add(emptyHome);
                SettingsGpuCombo.Items.Add(emptySettings);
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
        }

        if (startMinimized && string.IsNullOrEmpty(shotPath))
        {
            Hide();
            return;
        }

        if (string.IsNullOrEmpty(shotPath)) return;

        await Task.Delay(1600);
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
        menu.Items.Add("显示窗口", null, (_, _) => Dispatcher.Invoke(RestoreFromTray));
        menu.Items.Add("开关自动调节", null, (_, _) => Dispatcher.Invoke(() =>
        {
            EnabledCheck.IsChecked = !(EnabledCheck.IsChecked ?? false);
        }));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => Dispatcher.Invoke(Close));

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

            var targetTag = cfg.GpuMonitorMode.ToString();
            foreach (ComboBoxItem item in MonitorModeCombo.Items)
            {
                if (string.Equals(item.Tag?.ToString(), targetTag, StringComparison.OrdinalIgnoreCase))
                {
                    MonitorModeCombo.SelectedItem = item;
                    break;
                }
            }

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
        cfg.ExitWithSteamVr = ExitWithSteamVrCheck.IsChecked ?? false;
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
        _service.TrySetSteamVrAutoLaunch(desired, out var status);
        if (!string.IsNullOrWhiteSpace(status))
        {
            AutoLaunchHintText.Text = status;
        }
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
        var defaults = new DynamicResConfig { IsAdvancedMode = keepAdvanced };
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
            _lastVrSnapshot = snap.SteamVr;

            VrDot.Fill = snap.SteamVr.Connected ? DotConnected : DotDisconnected;
            VrStatusText.Text = snap.SteamVr.Connected ? "SteamVR 已连接" : "等待 SteamVR";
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

            ResBackupText.Text = snap.OriginalResolutionPercent is int orig ? $"原始 {orig}%" : string.Empty;

            if (snap.Gpu.Available)
            {
                GpuPercentText.Text = $"{snap.SmoothedGpuPercent:0}%";
                MonitorSourceBadge.Text = $"检测: {snap.Gpu.SourceName}";

                VramText.Text = snap.Gpu.VramTotalMb > 0
                    ? $"{snap.Gpu.VramUsedMb / 1024.0:0.0} / {snap.Gpu.VramTotalMb / 1024.0:0.0} GB"
                    : (snap.Gpu.VramUsedMb > 0 ? $"{snap.Gpu.VramUsedMb / 1024.0:0.0} GB" : "--");

                PowerClockSubText.Text = FormatClockAndPower(snap.Gpu);
            }
            else
            {
                GpuPercentText.Text = "-- %";
                MonitorSourceBadge.Text = "检测: 不可用";
                VramText.Text = "--";
                PowerClockSubText.Text = string.Empty;
            }

            FpsText.Text = snap.SteamVr.Connected ? $"{snap.SteamVr.AppFps:0} FPS" : "--";
            FrameTimeSubText.Text = snap.SteamVr.Connected
                ? $"G {snap.SteamVr.GpuFrameTimeMs:0.0}ms / C {snap.SteamVr.CpuFrameTimeMs:0.0}ms"
                : string.Empty;

            AppText.Text = snap.SteamVr.HasSceneApp ? snap.SteamVr.SceneAppKey : "无运行中的 VR 应用";
            LastActionText.Text = snap.LastActionMessage ?? string.Empty;

            RefreshResolutionPixelAnnotations();
            TrendChart.PushSample(snap.SmoothedGpuPercent, snap.CurrentResolutionPercent);

            if (_trayIcon != null)
            {
                var tip = snap.SteamVr.Connected
                    ? $"GPU {snap.SmoothedGpuPercent:0}% | 分辨率 {snap.CurrentResolutionPercent}% | {snap.SteamVr.AppFps:0} FPS"
                    : $"GPU {snap.SmoothedGpuPercent:0}% | 等待 SteamVR";
                _trayIcon.Text = tip.Length > 63 ? tip[..63] : tip;
            }
        });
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
