using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace SteamVRDynamicRes.App.Controls;

/// <summary>
/// Modern dual-series telemetry chart with subtle gradient area fill for GPU occupancy (%)
/// and crisp resolution line (%).
/// </summary>
public sealed class SparklineCanvas : FrameworkElement
{
    private readonly List<(double Gpu, double Res)> _points = new(128);
    private const int MaxPoints = 120;

    private double _triggerDown = 90;
    private double _stopDown = 80;
    private double _triggerUp = 65;

    private static readonly Brush BgBrush = Freeze(new SolidColorBrush(Color.FromRgb(18, 21, 27)));
    private static readonly Pen BorderPen = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(38, 43, 54)), 1));
    private static readonly Pen GridPen = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(30, 34, 43)), 1));
    private static readonly Pen TriggerDownPen = Freeze(CreateDashedPen(Color.FromArgb(120, 232, 102, 102)));
    private static readonly Pen StopDownPen = Freeze(CreateDashedPen(Color.FromArgb(85, 226, 176, 92)));
    private static readonly Pen TriggerUpPen = Freeze(CreateDashedPen(Color.FromArgb(80, 90, 186, 134)));
    private static readonly Pen GpuLinePen = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(94, 162, 255)), 1.75));
    private static readonly Pen ResLinePen = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(234, 179, 88)), 1.75));
    private static readonly Brush GpuAreaFill = Freeze(new LinearGradientBrush(
        Color.FromArgb(52, 94, 162, 255),
        Color.FromArgb(0, 94, 162, 255),
        new Point(0, 0),
        new Point(0, 1)));
    private static readonly Brush AxisTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(106, 114, 130)));
    private static readonly Typeface AxisTypeface = new("Cascadia Mono, Consolas");

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private static Pen CreateDashedPen(Color color)
    {
        var pen = new Pen(new SolidColorBrush(color), 1.0)
        {
            DashStyle = new DashStyle([3, 4], 0)
        };
        return pen;
    }

    public void SetThresholds(double triggerDown, double stopDown, double triggerUp)
    {
        _triggerDown = triggerDown;
        _stopDown = stopDown;
        _triggerUp = triggerUp;
        InvalidateVisual();
    }

    public void PushSample(double gpuPercent, double resolutionPercent)
    {
        _points.Add((Math.Clamp(gpuPercent, 0, 100), Math.Clamp(resolutionPercent, 0, 200)));
        if (_points.Count > MaxPoints)
        {
            _points.RemoveAt(0);
        }

        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 8 || h <= 8) return;

        dc.DrawRoundedRectangle(BgBrush, BorderPen, new Rect(0, 0, w, h), 6, 6);

        const double padLeft = 28;
        const double padRight = 6;
        const double padTop = 9;
        const double padBottom = 9;
        var plotW = Math.Max(1, w - padLeft - padRight);
        var plotH = Math.Max(1, h - padTop - padBottom);
        var bottomY = padTop + plotH;

        double MapY(double value, double maxVal) =>
            padTop + plotH * (1.0 - Math.Clamp(value / maxVal, 0.0, 1.0));

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (var mark in new[] { 100.0, 50.0, 0.0 })
        {
            var y = MapY(mark, 100.0);
            if (mark is > 0 and < 100)
            {
                dc.DrawLine(GridPen, new Point(padLeft, y), new Point(w - padRight, y));
            }

            var ft = new FormattedText(
                mark.ToString("0", CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture,
                System.Windows.FlowDirection.LeftToRight,
                AxisTypeface,
                9.5,
                AxisTextBrush,
                dpi);
            dc.DrawText(ft, new Point(5, y - ft.Height / 2));
        }

        dc.DrawLine(TriggerDownPen, new Point(padLeft, MapY(_triggerDown, 100.0)), new Point(w - padRight, MapY(_triggerDown, 100.0)));
        dc.DrawLine(StopDownPen, new Point(padLeft, MapY(_stopDown, 100.0)), new Point(w - padRight, MapY(_stopDown, 100.0)));
        dc.DrawLine(TriggerUpPen, new Point(padLeft, MapY(_triggerUp, 100.0)), new Point(w - padRight, MapY(_triggerUp, 100.0)));

        if (_points.Count < 2) return;

        double maxResAxis = 100.0;
        foreach (var p in _points)
        {
            if (p.Res > maxResAxis) maxResAxis = Math.Ceiling(p.Res / 25.0) * 25.0;
        }

        var stepX = plotW / (MaxPoints - 1);
        var startIndexOffset = MaxPoints - _points.Count;

        Point GpuPoint(int i) => new(padLeft + (startIndexOffset + i) * stepX, MapY(_points[i].Gpu, 100.0));
        Point ResPoint(int i) => new(padLeft + (startIndexOffset + i) * stepX, MapY(_points[i].Res, maxResAxis));

        // Soft gradient area under GPU curve
        var areaGeo = new StreamGeometry();
        using (var ctx = areaGeo.Open())
        {
            var first = GpuPoint(0);
            ctx.BeginFigure(new Point(first.X, bottomY), true, true);
            ctx.LineTo(first, false, false);
            for (var i = 1; i < _points.Count; i++)
            {
                ctx.LineTo(GpuPoint(i), false, false);
            }

            var last = GpuPoint(_points.Count - 1);
            ctx.LineTo(new Point(last.X, bottomY), false, false);
        }
        areaGeo.Freeze();
        dc.DrawGeometry(GpuAreaFill, null, areaGeo);

        DrawPolyline(dc, GpuLinePen, GpuPoint);
        DrawPolyline(dc, ResLinePen, ResPoint);
    }

    private void DrawPolyline(DrawingContext dc, Pen pen, Func<int, Point> pointAt)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(pointAt(0), false, false);
            for (var i = 1; i < _points.Count; i++)
            {
                ctx.LineTo(pointAt(i), true, false);
            }
        }
        geometry.Freeze();
        dc.DrawGeometry(null, pen, geometry);
    }
}
