// SoundComfort - time chart with hover read-out (crosshair, dots and values), drawn directly.
// Copyright (c) icscodesings. All rights reserved.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SoundComfort.Core;

namespace SoundComfort.App.Controls;

internal enum ChartStyle { Lines, Bars }

/// <summary>One line (or bar set) of a chart.</summary>
internal sealed record ChartSeries(string Name, Brush Stroke, double Thickness, bool Filled, Func<float, string> Format);

/// <summary>
/// A chart of the last 30 s / 5 min / 30 min. Moving the mouse over it shows a vertical line,
/// a dot on each series and a small card with the time and the values at that moment.
/// </summary>
internal sealed class InteractiveChart : FrameworkElement
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-ES");
    private static readonly Typeface Face = new(Theme.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface FaceBold = new(Theme.Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private const double AxisHeight = 20;

    private ChartSeries[] _series = Array.Empty<ChartSeries>();
    private float[][] _data = Array.Empty<float[]>();
    private HistoryRange _range = HistoryRange.Seconds30;
    private double? _hoverX;

    public InteractiveChart()
    {
        MinHeight = 150;
        Cursor = Cursors.Cross;
        ClipToBounds = true;
    }

    public ChartStyle Style { get; init; } = ChartStyle.Lines;
    /// <summary>Fixed vertical range; values outside are clamped to the edge.</summary>
    public double Min { get; init; } = -60;
    public double Max { get; init; } = 0;
    /// <summary>A dotted horizontal reference (for example the comfort level) and its label.</summary>
    public double? Reference { get; set; }
    public string ReferenceLabel { get; set; } = "";
    /// <summary>Labels for the three horizontal grid lines (bottom, middle, top).</summary>
    public Func<double, string> AxisFormat { get; init; } = v => v.ToString("0", Es);

    public void Update(ChartSeries[] series, float[][] data, HistoryRange range)
    {
        _series = series;
        _data = data;
        _range = range;
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size available) =>
        new(double.IsInfinity(available.Width) ? 300 : available.Width, double.IsNaN(Height) ? MinHeight : Height);

    protected override void OnMouseMove(MouseEventArgs e) { _hoverX = e.GetPosition(this).X; InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { _hoverX = null; InvalidateVisual(); }

    /// <summary>Shows the read-out at a fraction of the width (self-test screenshots).</summary>
    public void HoverAt(double fraction) { _hoverX = fraction * ActualWidth; InvalidateVisual(); }

    private double PlotHeight => Math.Max(10, ActualHeight - AxisHeight);
    private double Y(double v) => (Max - Math.Clamp(v, Min, Max)) / (Max - Min) * PlotHeight;
    private double X(int i, int n) => n <= 1 ? 0 : ActualWidth * i / (n - 1);

    private FormattedText Text(string s, double size, Brush b, bool bold = false) =>
        new(s, Es, FlowDirection.LeftToRight, bold ? FaceBold : Face, size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = PlotHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, ActualHeight));  // hit area

        // Grid: three faint lines with their values on the right.
        var grid = new Pen(Theme.Separator, 1);
        foreach (var v in new[] { Min, (Min + Max) / 2, Max })
        {
            double y = Math.Round(Math.Clamp(Y(v), 0.5, h - 0.5)) + 0.5;
            dc.DrawLine(grid, new Point(0, y), new Point(w, y));
            var t = Text(AxisFormat(v), 10, Theme.TextFaint);
            dc.DrawText(t, new Point(w - t.Width - 2, Math.Clamp(y - t.Height - 1, 0, h - t.Height)));
        }
        if (Style == ChartStyle.Bars && Min < 0 && Max > 0)
            dc.DrawLine(new Pen(Theme.TextFaint, 1), new Point(0, Y(0)), new Point(w, Y(0)));
        if (Reference is double r)
        {
            var dash = new Pen(Theme.TextMuted, 1) { DashStyle = new DashStyle(new double[] { 1, 4 }, 0), DashCap = PenLineCap.Round };
            dc.DrawLine(dash, new Point(0, Y(r)), new Point(w, Y(r)));
            if (ReferenceLabel.Length > 0)
            {
                var t = Text(ReferenceLabel, 10, Theme.TextMuted);
                dc.DrawText(t, new Point(4, Math.Max(0, Y(r) - t.Height - 2)));
            }
        }

        // Time axis.
        var left = Text(Ago(MeterHistory.Span(_range).TotalSeconds), 10, Theme.TextFaint);
        dc.DrawText(left, new Point(0, h + 4));
        var right = Text("ahora", 10, Theme.TextFaint);
        dc.DrawText(right, new Point(w - right.Width, h + 4));

        for (int s = 0; s < _series.Length && s < _data.Length; s++)
        {
            if (Style == ChartStyle.Bars) DrawBars(dc, _data[s], _series[s]);
            else DrawLine(dc, _data[s], _series[s]);
        }
        if (_hoverX is double hx) DrawHover(dc, hx);
    }

    private void DrawLine(DrawingContext dc, float[] data, ChartSeries s)
    {
        int n = data.Length;
        if (n < 2) return;
        double h = PlotHeight;
        var line = new StreamGeometry();
        var area = new StreamGeometry();
        using (var c = line.Open())
        using (var a = area.Open())
        {
            bool open = false;
            Point first = default, last = default;
            void CloseArea()
            {
                if (!open) return;
                a.LineTo(new Point(last.X, h), false, false);
                a.LineTo(new Point(first.X, h), false, false);
            }
            for (int i = 0; i < n; i++)
            {
                float v = data[i];
                if (!float.IsFinite(v)) { CloseArea(); open = false; continue; }
                var p = new Point(X(i, n), Y(v));
                if (!open) { c.BeginFigure(p, false, false); a.BeginFigure(p, true, true); first = p; open = true; }
                else { c.LineTo(p, true, true); a.LineTo(p, false, true); }
                last = p;
            }
            CloseArea();
        }
        line.Freeze();
        area.Freeze();
        if (s.Filled && s.Stroke is SolidColorBrush sb)
        {
            var c = sb.Color;
            var fill = new LinearGradientBrush(Color.FromArgb(0x48, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B), 90);
            fill.Freeze();
            dc.DrawGeometry(fill, null, area);
        }
        dc.DrawGeometry(null, new Pen(s.Stroke, s.Thickness) { LineJoin = PenLineJoin.Round }, line);
    }

    /// <summary>Bars from zero: positive values in the series colour, negative ones in white.</summary>
    private void DrawBars(DrawingContext dc, float[] data, ChartSeries s)
    {
        int n = data.Length;
        double bw = Math.Max(1, ActualWidth / n - 1);
        double zero = Y(Math.Clamp(0, Min, Max));
        for (int i = 0; i < n; i++)
        {
            float v = data[i];
            if (!float.IsFinite(v) || Math.Abs(v) < 0.05) continue;
            double y = Y(v);
            double x = X(i, n) - bw / 2;
            dc.DrawRectangle(v >= 0 ? s.Stroke : Theme.Text, null, new Rect(x, Math.Min(y, zero), bw, Math.Max(1, Math.Abs(zero - y))));
        }
    }

    private void DrawHover(DrawingContext dc, double hx)
    {
        int n = _data.Length > 0 ? _data[0].Length : 0;
        if (n < 2) return;
        int i = (int)Math.Round(Math.Clamp(hx / Math.Max(1, ActualWidth), 0, 1) * (n - 1));
        double x = X(i, n), h = PlotHeight;
        dc.DrawLine(new Pen(Theme.TextMuted, 1), new Point(x, 0), new Point(x, h));

        double secondsAgo = (n - 1 - i) * MeterHistory.StepSeconds(_range);
        var lines = new List<(string Text, Brush Brush, bool Bold)> { (secondsAgo < 0.05 ? "Ahora" : Capital(Ago(secondsAgo)), Theme.TextMuted, false) };
        for (int s = 0; s < _series.Length && s < _data.Length; s++)
        {
            float v = _data[s][i];
            lines.Add(($"{_series[s].Name}  {(float.IsFinite(v) ? _series[s].Format(v) : "sin sonido")}", _series[s].Stroke, true));
            if (float.IsFinite(v) && Style == ChartStyle.Lines)
            {
                dc.DrawEllipse(Theme.Background, new Pen(_series[s].Stroke, 2), new Point(x, Y(v)), 4, 4);
            }
        }

        // Read-out card next to the line, flipped to the left near the right edge.
        var texts = lines.ConvertAll(l => Text(l.Text, l.Bold ? 12 : 11, l.Bold ? Theme.Text : l.Brush, l.Bold));
        double cw = 0, ch = 0;
        foreach (var t in texts) { cw = Math.Max(cw, t.Width); ch += t.Height + 2; }
        cw += 24; ch += 14;
        double cx = x + 12 + cw > ActualWidth ? x - 12 - cw : x + 12;
        var card = new Rect(Math.Max(0, cx), 6, cw, ch);
        dc.DrawRoundedRectangle(Theme.Raised, new Pen(Theme.CardBorder, 1), card, 10, 10);
        double ty = card.Top + 7;
        for (int k = 0; k < texts.Count; k++)
        {
            double tx = card.Left + 12;
            if (k > 0)
            {
                dc.DrawEllipse(lines[k].Brush, null, new Point(tx - 4, ty + texts[k].Height / 2), 2.5, 2.5);
                tx += 4;
            }
            dc.DrawText(texts[k], new Point(tx, ty));
            ty += texts[k].Height + 2;
        }
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpper(s[0], Es) + s[1..];

    /// <summary>"hace 12 s", "hace 2 min 30 s", "hace 30 min".</summary>
    internal static string Ago(double seconds)
    {
        if (seconds < 60) return $"hace {Math.Round(seconds):0} s";
        int total = (int)Math.Round(seconds);
        int m = total / 60, s = total % 60;
        return s == 0 || m >= 10 ? $"hace {m} min" : $"hace {m} min {s} s";
    }
}
