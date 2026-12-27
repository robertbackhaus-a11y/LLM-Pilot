using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using LLM_Pilot.Core.Metrics;

namespace LLM_Pilot.Controls;

/// <summary>
/// Minimal line chart for live telemetry. It draws the samples it is given with a
/// <see cref="DrawingContext"/> - no external charting package, no per-point WPF objects, so
/// memory stays bounded and the UI thread only repaints on a timer.
/// The axes are drawn explicitly: a time axis (HH:mm:ss) along the bottom and a value axis with
/// the measurement unit on the left, both with grid lines. The value range comes from
/// <see cref="ChartAxis"/>, which clamps the lower bound to 0 for non-negative measurements.
/// </summary>
public class LineChart : FrameworkElement
{
    private IReadOnlyList<(DateTimeOffset Time, double Value)> _points = Array.Empty<(DateTimeOffset, double)>();
    /// <summary>EC06: periods that were never observed. Each one is drawn as a vertical marker so a hole in
    /// the history is visible instead of being silently connected by the line. Never interpolated.</summary>
    private IReadOnlyList<DateTimeOffset> _gaps = Array.Empty<DateTimeOffset>();
    private double _fixedMin;
    private double _fixedMax = 1;
    private bool _autoScale = true;

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(LineChart), new PropertyMetadata(Brushes.DodgerBlue));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(LineChart), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty ValueLabelProperty = DependencyProperty.Register(
        nameof(ValueLabel), typeof(string), typeof(LineChart), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(
        nameof(Unit), typeof(string), typeof(LineChart), new PropertyMetadata(string.Empty));

    /// <summary>Follows the theme, so that a theme change repaints the chart at once.</summary>
    public static readonly DependencyProperty BackgroundProperty = DependencyProperty.Register(
        nameof(Background), typeof(Brush), typeof(LineChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public LineChart() => SetResourceReference(BackgroundProperty, "PanelBrush");

    public Brush? Background { get => (Brush?)GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string ValueLabel { get => (string)GetValue(ValueLabelProperty); set => SetValue(ValueLabelProperty, value); }

    /// <summary>Measurement unit shown on the value axis (e.g. "%", "°C", "W").</summary>
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }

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
        _points = points ?? Array.Empty<(DateTimeOffset, double)>();
        InvalidateVisual();
    }

    /// <summary>
    /// EC06: replaces the gap markers of this chart. A gap is a period that was never observed; it is drawn as
    /// a vertical dashed line at the period's start and is never turned into a value of 0.
    /// </summary>
    public void SetGaps(IReadOnlyList<DateTimeOffset> gaps)
    {
        _gaps = gaps ?? Array.Empty<DateTimeOffset>();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var bg = Background;
        if (bg is not null) dc.DrawRectangle(bg, null, new Rect(RenderSize));

        var border = TryBrush("BorderBrush");
        if (border is not null) dc.DrawRectangle(null, new Pen(border, 1), new Rect(0.5, 0.5, Math.Max(0, RenderSize.Width - 1), Math.Max(0, RenderSize.Height - 1)));

        var w = RenderSize.Width;
        var h = RenderSize.Height;
        if (w < 40 || h < 40) return;

        var muted = TryBrush("MutedBrush") ?? Brushes.Gray;
        var fg = TryBrush("ForegroundBrush") ?? Brushes.Black;
        var grid = TryBrush("BorderBrush");
        var unit = Unit ?? string.Empty;

        // Title row on top, time axis at the bottom, value labels on the left. The plot area starts
        // below the title row so the title and the topmost value label cannot overlap.
        var left = 42.0;
        var right = 10.0;
        var top = 28.0;
        var bottom = 18.0;
        var plotW = w - left - right;
        var plotH = h - top - bottom;
        if (plotW <= 4 || plotH <= 4) return;

        var smallFont = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        var range = ResolveRange();
        var timeTicks = TimeTicks();

        // Grid lines: value grid at the four quarter steps, time grid at the axis ticks.
        if (grid is not null)
        {
            var gridPen = new Pen(grid, 1);
            gridPen.Freeze();
            for (int i = 0; i <= 4; i++)
            {
                var y = top + plotH * i / 4.0;
                dc.DrawLine(gridPen, new Point(left, y), new Point(left + plotW, y));
            }
            foreach (var tick in timeTicks)
            {
                var x = left + plotW * Fraction(tick.Time, timeTicks);
                dc.DrawLine(gridPen, new Point(x, top), new Point(x, top + plotH));
            }
        }

        // Value axis labels (top / middle / bottom) including the unit on the topmost label.
        for (int i = 0; i <= 2; i++)
        {
            var value = range.Max - range.Span * i / 2.0;
            var text = new FormattedText(FormatValue(value) + (i == 0 && unit.Length > 0 ? " " + unit : string.Empty),
                CultureInfo.CurrentCulture, FlowDirection.LeftToRight, smallFont, 9, muted, 1);
            var y = top + plotH * i / 2.0 - text.Height / 2;
            dc.DrawText(text, new Point(Math.Max(0, left - 4 - text.Width), y));
        }

        // Time axis labels: first tick left-aligned, last one right-aligned, middle ones centred.
        for (int i = 0; i < timeTicks.Count; i++)
        {
            var tick = timeTicks[i];
            var text = new FormattedText(tick.Label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                smallFont, 9, muted, 1);
            var x = left + plotW * Fraction(tick.Time, timeTicks);
            if (i == 0) x = left;
            else if (i == timeTicks.Count - 1) x = left + plotW - text.Width;
            else x = Math.Max(left, Math.Min(x - text.Width / 2, left + plotW - text.Width));
            dc.DrawText(text, new Point(x, top + plotH + 3));
        }

        DrawGaps(dc, grid, left, top, plotW, plotH, timeTicks);

        if (_points.Count == 0)
        {
            var empty = new FormattedText(Strings.Get("no data yet"), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 10, muted, 1);
            dc.DrawText(empty, new Point(left + (plotW - empty.Width) / 2, top + (plotH - empty.Height) / 2));
            DrawTitle(dc, fg, w, right);
            return;
        }

        var t0 = _points[0].Time;
        var t1 = _points[^1].Time;

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            bool started = false;
            for (int i = 0; i < _points.Count; i++)
            {
                var p = _points[i];
                var x = left + plotW * TimeFraction(p.Time, t0, t1);
                var norm = Math.Clamp((p.Value - range.Min) / range.Span, 0, 1);
                var y = top + plotH * (1 - norm);
                if (!started) { ctx.BeginFigure(new Point(x, y), false, false); started = true; }
                else ctx.LineTo(new Point(x, y), true, false);
            }
        }
        geometry.Freeze();
        var stroke = Stroke ?? Brushes.DodgerBlue;
        if (_points.Count > 1) dc.DrawGeometry(null, new Pen(stroke, 1.6), geometry);
        else
        {
            var p = _points[0];
            var norm = Math.Clamp((p.Value - range.Min) / range.Span, 0, 1);
            dc.DrawEllipse(stroke, null, new Point(left, top + plotH * (1 - norm)), 2, 2);
        }

        DrawTitle(dc, fg, w, right);
    }

    /// <summary>
    /// EC06: draws one vertical marker per unobserved period. The marker sits at the period's start, so an
    /// unobserved day/week/month is recognisable as a hole in the series instead of being interpolated.
    /// </summary>
    private void DrawGaps(DrawingContext dc, Brush? grid, double left, double top, double plotW, double plotH,
        IReadOnlyList<TimeTick> timeTicks)
    {
        if (_gaps is null || _gaps.Count == 0 || timeTicks.Count == 0) return;
        var pen = new Pen(grid ?? Brushes.Gray, 1) { DashStyle = new DashStyle(new double[] { 2, 2 }, 0) };
        pen.Freeze();
        var first = timeTicks[0].Time;
        var last = timeTicks[^1].Time;
        foreach (var gap in _gaps)
        {
            var x = left + plotW * TimeFraction(gap, first, last);
            dc.DrawLine(pen, new Point(x, top), new Point(x, top + plotH));
        }
    }

    private void DrawTitle(DrawingContext dc, Brush fg, double w, double right)
    {
        var title = new FormattedText(Title ?? string.Empty, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 12, fg, 1);
        dc.DrawText(title, new Point(4, 3));

        var label = ValueLabel ?? string.Empty;
        if (label.Length > 0)
        {
            var f = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 10, TryBrush("MutedBrush") ?? Brushes.Gray, 1);
            if (f.Width > 0) dc.DrawText(f, new Point(Math.Max(4, w - right - f.Width), 4));
        }
    }

    /// <summary>Value range: fixed range when <see cref="AutoScaleY"/> is off, otherwise the shared rule.</summary>
    private AxisRange ResolveRange()
    {
        if (!_autoScale)
        {
            var min = Math.Max(0, _fixedMin); // never show a negative axis for these measurements
            var max = _fixedMax <= min ? min + 1 : _fixedMax;
            return new AxisRange(min, max);
        }
        if (_points.Count == 0) return new AxisRange(0, 1);

        var values = new double[_points.Count];
        for (int i = 0; i < _points.Count; i++) values[i] = _points[i].Value;
        return ChartAxis.Range(values);
    }

    /// <summary>Time-axis ticks; a degenerate span yields a single tick.</summary>
    private IReadOnlyList<TimeTick> TimeTicks()
    {
        if (_points.Count == 0) return Array.Empty<TimeTick>();
        var t0 = _points[0].Time;
        var t1 = _points[^1].Time;
        if ((t1 - t0).TotalSeconds <= 0) return new[] { new TimeTick(t1, ChartAxis.Format(t1)) };
        return ChartAxis.TimeTicks(t0, t1, maxTicks: 4, ChartAxis.FormatFor(t1 - t0));
    }

    private static double TimeFraction(DateTimeOffset time, DateTimeOffset first, DateTimeOffset last)
    {
        var span = (last - first).TotalSeconds;
        if (!(span > 0)) return 0;
        return Math.Clamp((time - first).TotalSeconds / span, 0, 1);
    }

    private static double Fraction(DateTimeOffset time, IReadOnlyList<TimeTick> ticks)
    {
        if (ticks.Count == 0) return 0;
        var first = ticks[0].Time;
        var last = ticks[^1].Time;
        return TimeFraction(time, first, last);
    }

    private static string FormatValue(double value)
    {
        var a = Math.Abs(value);
        string format = a >= 100 ? "0" : a >= 10 ? "0.#" : "0.##";
        // ST01: axis labels follow the UI culture, not the OS culture, via the central Format.
        return LLM_Pilot.Core.Formatting.Format.Number(value, format);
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
