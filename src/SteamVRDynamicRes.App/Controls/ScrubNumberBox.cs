using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;

namespace SteamVRDynamicRes.App.Controls;

/// <summary>
/// Modern integrated property scrub bar (Blender 4 / Figma style):
/// - Left side: property label; Right side: crisp value + optional muted extra text (e.g. "· 1880*1880").
/// - Subtle bottom accent progress track + soft tint fill.
/// - Press &amp; drag left/right anywhere on the row to scrub (Shift = fine); click to type number directly.
/// </summary>
public sealed class ScrubNumberBox : UserControl
{
    public static readonly DependencyProperty LabelProperty =
        DependencyProperty.Register(nameof(Label), typeof(string), typeof(ScrubNumberBox),
            new FrameworkPropertyMetadata(string.Empty, OnVisualPropertyChanged));

    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(double), typeof(ScrubNumberBox),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnVisualPropertyChanged));

    public static readonly DependencyProperty MinimumProperty =
        DependencyProperty.Register(nameof(Minimum), typeof(double), typeof(ScrubNumberBox),
            new FrameworkPropertyMetadata(0.0, OnVisualPropertyChanged));

    public static readonly DependencyProperty MaximumProperty =
        DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(ScrubNumberBox),
            new FrameworkPropertyMetadata(100.0, OnVisualPropertyChanged));

    public static readonly DependencyProperty StepProperty =
        DependencyProperty.Register(nameof(Step), typeof(double), typeof(ScrubNumberBox),
            new FrameworkPropertyMetadata(1.0));

    public static readonly DependencyProperty PixelsPerStepProperty =
        DependencyProperty.Register(nameof(PixelsPerStep), typeof(double), typeof(ScrubNumberBox),
            new FrameworkPropertyMetadata(4.5));

    public static readonly DependencyProperty SuffixProperty =
        DependencyProperty.Register(nameof(Suffix), typeof(string), typeof(ScrubNumberBox),
            new FrameworkPropertyMetadata(string.Empty, OnVisualPropertyChanged));

    public static readonly DependencyProperty ExtraTextProperty =
        DependencyProperty.Register(nameof(ExtraText), typeof(string), typeof(ScrubNumberBox),
            new FrameworkPropertyMetadata(string.Empty, OnVisualPropertyChanged));

    public static readonly DependencyProperty DecimalsProperty =
        DependencyProperty.Register(nameof(Decimals), typeof(int), typeof(ScrubNumberBox),
            new FrameworkPropertyMetadata(0, OnVisualPropertyChanged));

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public double Step
    {
        get => (double)GetValue(StepProperty);
        set => SetValue(StepProperty, value);
    }

    public double PixelsPerStep
    {
        get => (double)GetValue(PixelsPerStepProperty);
        set => SetValue(PixelsPerStepProperty, value);
    }

    public string Suffix
    {
        get => (string)GetValue(SuffixProperty);
        set => SetValue(SuffixProperty, value);
    }

    public string ExtraText
    {
        get => (string)GetValue(ExtraTextProperty);
        set => SetValue(ExtraTextProperty, value);
    }

    public int Decimals
    {
        get => (int)GetValue(DecimalsProperty);
        set => SetValue(DecimalsProperty, value);
    }

    public event Action<double>? ValuePreviewChanged;
    public event Action<double>? ValueCommitted;

    private static readonly Brush BgNormal = Freeze(new SolidColorBrush(Color.FromRgb(29, 32, 40)));
    private static readonly Brush BgHover = Freeze(new SolidColorBrush(Color.FromRgb(35, 39, 49)));
    private static readonly Brush BgDrag = Freeze(new SolidColorBrush(Color.FromRgb(38, 43, 55)));
    private static readonly Brush BorderNormal = Freeze(new SolidColorBrush(Color.FromRgb(45, 50, 62)));
    private static readonly Brush BorderHover = Freeze(new SolidColorBrush(Color.FromRgb(68, 78, 98)));
    private static readonly Brush BorderActive = Freeze(new SolidColorBrush(Color.FromRgb(82, 146, 245)));

    private static readonly Brush SoftFillNormal = Freeze(new SolidColorBrush(Color.FromArgb(10, 120, 170, 255)));
    private static readonly Brush SoftFillActive = Freeze(new SolidColorBrush(Color.FromArgb(24, 90, 155, 255)));
    private static readonly Brush TrackBarNormal = Freeze(new SolidColorBrush(Color.FromArgb(165, 92, 148, 230)));
    private static readonly Brush TrackBarActive = Freeze(new SolidColorBrush(Color.FromRgb(104, 172, 255)));

    private static readonly Brush LabelBrush = Freeze(new SolidColorBrush(Color.FromRgb(160, 168, 184)));
    private static readonly Brush ValueBrush = Freeze(new SolidColorBrush(Color.FromRgb(240, 243, 248)));
    private static readonly Brush ExtraBrush = Freeze(new SolidColorBrush(Color.FromRgb(130, 140, 158)));

    private readonly Border _outerBorder;
    private readonly Border _softFill;
    private readonly Border _bottomTrack;
    private readonly TextBlock _labelText;
    private readonly TextBlock _valueText;
    private readonly TextBlock _extraText;
    private readonly StackPanel _valuePanel;
    private readonly TextBox _editBox;

    private bool _isPointerDown;
    private bool _isDragging;
    private bool _isEditing;
    private Point _downPoint;
    private Point _lastPoint;
    private double _startValue;
    private double _accumulatedPixels;

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    public ScrubNumberBox()
    {
        Height = 34;
        MinWidth = 140;
        SnapsToDevicePixels = true;

        var rootGrid = new Grid { ClipToBounds = true };

        _softFill = new Border
        {
            Background = SoftFillNormal,
            HorizontalAlignment = HorizontalAlignment.Left,
            IsHitTestVisible = false
        };

        _bottomTrack = new Border
        {
            Background = TrackBarNormal,
            Height = 2,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false
        };

        var contentGrid = new Grid { Margin = new Thickness(11, 0, 11, 0) };
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _labelText = new TextBlock
        {
            Foreground = LabelBrush,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI, Microsoft YaHei UI"),
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        Grid.SetColumn(_labelText, 0);

        _valueText = new TextBlock
        {
            Foreground = ValueBrush,
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas, Segoe UI"),
            FontSize = 12.5,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };

        _extraText = new TextBlock
        {
            Foreground = ExtraBrush,
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas, Segoe UI"),
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 0),
            IsHitTestVisible = false
        };

        _valuePanel = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        _valuePanel.Children.Add(_valueText);
        _valuePanel.Children.Add(_extraText);
        Grid.SetColumn(_valuePanel, 1);

        _editBox = new TextBox
        {
            Visibility = Visibility.Collapsed,
            Background = new SolidColorBrush(Color.FromRgb(18, 21, 27)),
            Foreground = ValueBrush,
            CaretBrush = ValueBrush,
            BorderBrush = BorderActive,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Right,
            VerticalContentAlignment = VerticalAlignment.Center,
            Width = 84,
            Height = 24,
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas, Segoe UI"),
            FontSize = 12.5,
            Padding = new Thickness(6, 0, 6, 0)
        };
        _editBox.KeyDown += OnEditBoxKeyDown;
        _editBox.LostKeyboardFocus += OnEditBoxLostFocus;
        Grid.SetColumn(_editBox, 1);

        contentGrid.Children.Add(_labelText);
        contentGrid.Children.Add(_valuePanel);
        contentGrid.Children.Add(_editBox);

        rootGrid.Children.Add(_softFill);
        rootGrid.Children.Add(_bottomTrack);
        rootGrid.Children.Add(contentGrid);

        _outerBorder = new Border
        {
            Background = BgNormal,
            BorderBrush = BorderNormal,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Cursor = Cursors.SizeWE,
            Child = rootGrid
        };

        _outerBorder.MouseEnter += (_, _) => UpdateChrome();
        _outerBorder.MouseLeave += (_, _) => UpdateChrome();
        _outerBorder.MouseLeftButtonDown += OnOuterMouseDown;
        _outerBorder.MouseMove += OnOuterMouseMove;
        _outerBorder.MouseLeftButtonUp += OnOuterMouseUp;
        _outerBorder.LostMouseCapture += OnOuterLostCapture;

        SizeChanged += (_, _) => UpdateFillWidth();

        Content = _outerBorder;
        RefreshVisual();
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ScrubNumberBox box)
        {
            box.RefreshVisual();
        }
    }

    private void OnOuterMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_isEditing) return;

        _isPointerDown = true;
        _isDragging = false;
        _downPoint = e.GetPosition(_outerBorder);
        _lastPoint = _downPoint;
        _startValue = Value;
        _accumulatedPixels = 0;
        _outerBorder.CaptureMouse();
        e.Handled = true;
        UpdateChrome();
    }

    private void OnOuterMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isPointerDown || _isEditing) return;

        var pos = e.GetPosition(_outerBorder);
        var dxFromDown = pos.X - _downPoint.X;

        if (!_isDragging && Math.Abs(dxFromDown) >= 4.0)
        {
            _isDragging = true;
            _lastPoint = pos;
            UpdateChrome();
        }

        if (_isDragging)
        {
            var deltaX = pos.X - _lastPoint.X;
            _lastPoint = pos;

            var fineFactor = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 0.25 : 1.0;
            _accumulatedPixels += deltaX * fineFactor;

            var step = Math.Max(0.0001, Step);
            var pxPerStep = Math.Max(1.0, PixelsPerStep);
            var stepsDelta = Math.Round(_accumulatedPixels / pxPerStep);
            var next = ClampAndRound(_startValue + stepsDelta * step);

            if (Math.Abs(next - Value) > 1e-6)
            {
                Value = next;
                ValuePreviewChanged?.Invoke(next);
            }
        }
    }

    private void OnOuterMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPointerDown) return;

        var wasDragging = _isDragging;
        _isPointerDown = false;
        _isDragging = false;
        if (_outerBorder.IsMouseCaptured)
        {
            _outerBorder.ReleaseMouseCapture();
        }

        UpdateChrome();
        e.Handled = true;

        if (wasDragging)
        {
            ValueCommitted?.Invoke(Value);
        }
        else
        {
            EnterEditMode();
        }
    }

    private void OnOuterLostCapture(object sender, MouseEventArgs e)
    {
        if (_isPointerDown)
        {
            var wasDragging = _isDragging;
            _isPointerDown = false;
            _isDragging = false;
            UpdateChrome();
            if (wasDragging)
            {
                ValueCommitted?.Invoke(Value);
            }
        }
    }

    private void EnterEditMode()
    {
        _isEditing = true;
        _editBox.Text = FormatPlainNumber(Value);
        _editBox.Visibility = Visibility.Visible;
        _valuePanel.Visibility = Visibility.Collapsed;
        _outerBorder.Cursor = Cursors.Arrow;
        _outerBorder.BorderBrush = BorderActive;

        _editBox.Focus();
        _editBox.SelectAll();
    }

    private void CommitEdit(bool save)
    {
        if (!_isEditing) return;
        _isEditing = false;

        var committed = false;
        if (save && double.TryParse(_editBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            Value = ClampAndRound(parsed);
            committed = true;
        }

        _editBox.Visibility = Visibility.Collapsed;
        _valuePanel.Visibility = Visibility.Visible;
        _outerBorder.Cursor = Cursors.SizeWE;
        RefreshVisual();
        UpdateChrome();

        if (committed)
        {
            ValueCommitted?.Invoke(Value);
        }
    }

    private void OnEditBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CommitEdit(save: true);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CommitEdit(save: false);
        }
    }

    private void OnEditBoxLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_isEditing)
        {
            CommitEdit(save: true);
        }
    }

    private double ClampAndRound(double raw)
    {
        var clamped = Math.Clamp(raw, Minimum, Maximum);
        return Math.Round(clamped, Math.Clamp(Decimals, 0, 3));
    }

    private string FormatPlainNumber(double val)
    {
        var d = Math.Clamp(Decimals, 0, 3);
        return d == 0
            ? Math.Round(val).ToString("0", CultureInfo.InvariantCulture)
            : val.ToString($"0.{new string('#', d)}", CultureInfo.InvariantCulture);
    }

    private void RefreshVisual()
    {
        _labelText.Text = Label;
        _valueText.Text = string.IsNullOrEmpty(Suffix)
            ? FormatPlainNumber(Value)
            : $"{FormatPlainNumber(Value)}{Suffix}";
        _extraText.Text = ExtraText;
        _extraText.Visibility = string.IsNullOrEmpty(ExtraText) ? Visibility.Collapsed : Visibility.Visible;
        UpdateFillWidth();
    }

    private void UpdateFillWidth()
    {
        var w = Math.Max(0, _outerBorder.ActualWidth - 2);
        var range = Maximum - Minimum;
        var ratio = range > 1e-6 ? Math.Clamp((Value - Minimum) / range, 0.0, 1.0) : 0.0;
        var fillW = w * ratio;
        _softFill.Width = fillW;
        _bottomTrack.Width = fillW;
    }

    private void UpdateChrome()
    {
        if (_isEditing)
        {
            _outerBorder.BorderBrush = BorderActive;
            return;
        }

        if (_isDragging)
        {
            _outerBorder.Background = BgDrag;
            _outerBorder.BorderBrush = BorderActive;
            _softFill.Background = SoftFillActive;
            _bottomTrack.Background = TrackBarActive;
        }
        else if (_outerBorder.IsMouseOver)
        {
            _outerBorder.Background = BgHover;
            _outerBorder.BorderBrush = BorderHover;
            _softFill.Background = SoftFillNormal;
            _bottomTrack.Background = TrackBarNormal;
        }
        else
        {
            _outerBorder.Background = BgNormal;
            _outerBorder.BorderBrush = BorderNormal;
            _softFill.Background = SoftFillNormal;
            _bottomTrack.Background = TrackBarNormal;
        }
    }
}
