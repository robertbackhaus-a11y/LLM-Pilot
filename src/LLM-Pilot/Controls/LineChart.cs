using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace LLM_Pilot.Controls;

/// <summary>
/// Minimal line chart for live telemetry. It draws the samples it is given with a
/// <see cref="DrawingContext"/> - no external charting package, no per-point WPF objects, so
/// memory stays bounded and the UI thread only repaints on a timer.
/// </summary>
public class LineChart : FrameworkElement
{
    private IReadOnlyList<(DateTimeOffset Time, double Value)> _points = Array.Empty<(DateTimeOffset, double)>();
    private double _minValue;
    private double _maxValue = 1;
    private bool _autoScale = true;
    private double _fixedMin;
    private double _fixedMax = 1;

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(LineChart), new PropertyMetadata(Brushes.DodgerBlue));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(LineChart), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty ValueLabelProperty = DependencyProperty.Register(
        nameof(ValueLabel), typeof(string), typeof(LineChart), new PropertyMetadata(string.Empty));

    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string ValueLabel { get => (string)GetValue(ValueLabelProperty); set => SetValue(ValueLabelProperty, value); }

    /// <summary>When false the y range is fixed (e.g. 0..100 %); otherwise it follows the data.</summary>
    public bool AutoScaleY
    {
        get => _autoScale;
        set { _autoScale = value; InvalidateVisual(); }
    }

    public void SetRange(double min, double max)
    {
        _fixedMin = min;
        _fixedMax = max <= min ? min + 1 : max;
        InvalidateVisual();
    }

    /// <summary>Replace the plotted samples. The caller owns the buffer, the control only reads it.</summary>
    public void SetPoints(IReadOnlyList<(DateTimeOffset Time, double Value)> points)
    {
        _points = points;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var bg = TryBrush("PanelBrush");
        if (bg is not null) dc.DrawRectangle(bg, null, new Rect(RenderSize));

        var border = TryBrush("BorderBrush");
        if (border is not null) dc.DrawRectangle(null, new Pen(border, 1), new Rect(0.5, 0.5, Math.Max(0, RenderSize.Width - 1), Math.Max(0, RenderSize.Height - 1)));

        var w = RenderSize.Width;
        var h = RenderSize.Height;
        if (w < 20 || h < 20) return;

        var left = 6.0;
        var right = 6.0;
        var top = 18.0;
        var bottom = 6.0;
        var plotW = w - left - right;
        var plotH = h - top - bottom;
        if (plotW <= 2 || plotH <= 2) return;

        var muted = TryBrush("MutedBrush") ?? Brushes.Gray;
        var fg = TryBrush("ForegroundBrush") ?? Brushes.Black;
        var grid = TryBrush("BorderBrush");

        // Horizontal grid lines (25/50/75 %) and the value scale.
        if (grid is not null)
        {
            var gridPen = new Pen(grid, 1);
            gridPen.Freeze();
            for (int i = 1; i < 4; i++)
            {
                var y = top + plotH * i / 4.0;
                dc.DrawLine(gridPen, new Point(left, y), new Point(left + plotW, y));
            }
        }

        double min, max;
        if (_autoScale)
        {
            min = double.PositiveInfinity;
            max = double.NegativeInfinity;
            foreach (var p in _points)
            {
                if (p.Value < min) min = p.Value;
                if (p.Value > max) max = p.Value;
            }
            if (min > max) { min = 0; max = 1; }
            if (max - min < 1e-9) { max = min + 1; }
            var pad = (max - min) * 0.1;
            min -= pad;
            max += pad;
        }
        else
        {
            min = _fixedMin;
            max = _fixedMax;
        }

        var t0 = _points.Count > 0 ? _points[0].Time : DateTimeOffset.Now;
        var t1 = _points.Count > 0 ? _points[_points.Count - 1].Time : DateTimeOffset.Now;
        var span = (t1 - t0).TotalSeconds;
        if (span <= 0) span = 1;
        var range = max - min;

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            bool started = false;
            for (int i = 0; i < _points.Count; i++)
            {
                var p = _points[i];
                var x = left + plotW * ((p.Time - t0).TotalSeconds / span);
                var norm = (p.Value - min) / range;
                if (norm < 0) norm = 0;
                if (norm > 1) norm = 1;
                var y = top + plotH * (1 - norm);
                if (!started) { ctx.BeginFigure(new Point(x, y), false, false); started = true; }
                else ctx.LineTo(new Point(x, y), true, false);
            }
        }
        geometry.Freeze();
        var stroke = Stroke ?? Brushes.DodgerBlue;
        if (_points.Count > 1) dc.DrawGeometry(null, new Pen(stroke, 1.6), geometry);
        else if (_points.Count == 1)
        {
            var p = _points[0];
            var norm = (p.Value - min) / range;
            var y = top + plotH * (1 - Math.Clamp(norm, 0, 1));
            dc.DrawEllipse(stroke, null, new Point(left, y), 2, 2);
        }

        var title = new FormattedText(Title ?? string.Empty, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 12, fg, 1);
        dc.DrawText(title, new Point(left, 3));

        var label = ValueLabel ?? string.Empty;
        if (label.Length > 0)
        {
            var f = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 12, muted, 1);
            dc.DrawText(f, new Point(Math.Max(left, w - right - f.Width - 2), 3));
        }

        var scale = new FormattedText(max.ToString("0.#") + " / " + min.ToString("0.#"), CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 10, muted, 1);
        dc.DrawText(scale, new Point(w - right - scale.Width, top + 1));
    }

    private Brush? TryBrush(string key)
    {
        try
        {
            var v = TryFindResource(key);
            return v as Brush;
        }
        catch { return null; }
    }
}
