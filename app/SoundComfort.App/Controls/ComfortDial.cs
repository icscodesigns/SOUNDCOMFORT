// SoundComfort - the big "comfort level" dial, the level bars and the 30 second history graph.
// Copyright (c) icscodesings. All rights reserved.
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using SoundComfort.Core;

namespace SoundComfort.App.Controls;

internal sealed class ComfortDial : FrameworkElement
{
    private const double StartDeg = 135, SweepDeg = 270, Thickness = 14;
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-ES");
    private double _level = 6;
    private double? _nowLevel;
    private bool _dragging, _hover;

    public ComfortDial()
    {
        Width = 236;
        Height = 236;
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
        AutomationProperties.SetName(this, "Nivel de confort");
        ToolTip = "Arrastra, usa la rueda del ratón o las flechas para elegir tu nivel";
    }

    /// <summary>Raised only for changes made by the user (level 1..10 in steps of 0.5).</summary>
    public event Action<double>? LevelChanged;

    public double Level
    {
        get => _level;
        set { _level = Math.Clamp(value, 1, 10); InvalidateVisual(); }
    }

    /// <summary>Where the sound is right now on the same scale, or null when nothing plays.</summary>
    public double? NowLevel
    {
        get => _nowLevel;
        set
        {
            if (value is double v && _nowLevel is double old && Math.Abs(v - old) < 0.02) return;
            _nowLevel = value;
            InvalidateVisual();
        }
    }

    private static double Frac(double level) => (Math.Clamp(level, 1, 10) - 1) / 9;

    private Point Center => new(ActualWidth / 2, ActualHeight / 2);
    private double Radius => Math.Min(ActualWidth, ActualHeight) / 2 - Thickness / 2 - 6;

    private Point PointAt(double fraction, double radius)
    {
        double a = (StartDeg + SweepDeg * fraction) * Math.PI / 180;
        return new Point(Center.X + radius * Math.Cos(a), Center.Y + radius * Math.Sin(a));
    }

    private Geometry Arc(double from, double to, double radius)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(PointAt(from, radius), false, false);
            c.ArcTo(PointAt(to, radius), new Size(radius, radius), 0, SweepDeg * (to - from) > 180,
                    SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double r = Radius;
        dc.DrawEllipse(Brushes.Transparent, null, Center, r + Thickness, r + Thickness);  // hit area
        var round = new Pen(Theme.Track, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, round, Arc(0, 1, r));

        double f = Frac(_level);
        if (f > 0.001)
        {
            var valuePen = new Pen(Theme.AccentGradient, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawGeometry(null, valuePen, Arc(0, f, r));
        }

        // Tick marks for 1..10.
        var tickPen = new Pen(Theme.TextFaint, 1.5);
        for (int i = 0; i <= 9; i++)
        {
            double tf = i / 9.0;
            dc.DrawLine(tickPen, PointAt(tf, r - Thickness - 2), PointAt(tf, r - Thickness - 7));
        }

        // Knob.
        var knob = PointAt(f, r);
        if (IsKeyboardFocused) dc.DrawEllipse(Theme.AccentSoft, null, knob, Thickness + 2, Thickness + 2);
        dc.DrawEllipse(Brushes.White, null, knob, _dragging || _hover ? Thickness / 2 + 2 : Thickness / 2 + 1, _dragging || _hover ? Thickness / 2 + 2 : Thickness / 2 + 1);

        // Current loudness marker on the inner ring.
        if (_nowLevel is double now)
        {
            var p = PointAt(Frac(now), r - Thickness - 14);
            dc.DrawEllipse(Theme.Text, null, p, 4, 4);
        }

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var big = Text(_level.ToString(_level % 1 == 0 ? "0" : "0.0", Es), 64, Theme.Text, FontWeights.SemiBold, Theme.DisplayFont, dpi);
        dc.DrawText(big, new Point(Center.X - big.Width / 2, Center.Y - big.Height / 2 - 12));
        var word = Text(Scales.ComfortWord((float)_level), 14, Theme.TextMuted, FontWeights.SemiBold, Theme.Font, dpi);
        dc.DrawText(word, new Point(Center.X - word.Width / 2, Center.Y + 26));
        var lufs = Text($"{Scales.ComfortToLufs((float)_level):0} LUFS".Replace("-", "−"), 12, Theme.TextFaint, FontWeights.Normal, Theme.Font, dpi);
        dc.DrawText(lufs, new Point(Center.X - lufs.Width / 2, Center.Y + 46));
    }

    internal static FormattedText Text(string s, double size, Brush brush, FontWeight weight, FontFamily family, double dpi) =>
        new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal), size, brush, dpi);

    private void SetFromUser(double level)
    {
        level = Math.Clamp(Math.Round(level * 2) / 2, 1, 10);
        if (level == _level) return;
        _level = level;
        InvalidateVisual();
        LevelChanged?.Invoke(level);
    }

    private void SetFromPoint(Point p)
    {
        double deg = Math.Atan2(p.Y - Center.Y, p.X - Center.X) * 180 / Math.PI;
        double rel = (deg - StartDeg + 720) % 360;          // 0..360 from the start of the arc
        if (rel > SweepDeg) rel = rel - SweepDeg < (360 - SweepDeg) / 2 ? SweepDeg : 0;  // dead zone at the bottom
        SetFromUser(1 + 9 * rel / SweepDeg);
    }

    protected override void OnMouseEnter(MouseEventArgs e) { _hover = true; InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { _hover = false; InvalidateVisual(); }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        _dragging = true;
        CaptureMouse();
        SetFromPoint(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging) SetFromPoint(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _dragging = false;
        ReleaseMouseCapture();
        InvalidateVisual();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) { _dragging = false; InvalidateVisual(); }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        SetFromUser(_level + Math.Sign(e.Delta) * 0.5);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        double? v = e.Key switch
        {
            Key.Left or Key.Down or Key.Subtract or Key.OemMinus => _level - 0.5,
            Key.Right or Key.Up or Key.Add or Key.OemPlus => _level + 0.5,
            Key.Home => 1,
            Key.End => 10,
            _ => null,
        };
        if (v is null) return;
        SetFromUser(v.Value);
        e.Handled = true;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
}

/// <summary>Horizontal loudness bar from −60 to 0 LUFS with an optional target marker.</summary>
internal sealed class LevelMeter : FrameworkElement
{
    public const double MinLufs = -60, MaxLufs = 0;
    private double _shown = MinLufs;

    public LevelMeter(Brush fill) { Fill = fill; Height = 10; }

    public Brush Fill { get; }
    public double? Target { get; set; }

    /// <summary>Sets the level; the bar falls smoothly and rises instantly, like a VU meter.</summary>
    public void Update(double lufs)
    {
        if (!double.IsFinite(lufs)) lufs = MinLufs;
        lufs = Math.Clamp(lufs, MinLufs, MaxLufs);
        double next = lufs > _shown ? lufs : _shown + (lufs - _shown) * 0.35;
        if (Math.Abs(next - _shown) < 0.05 && Target is null) return;
        _shown = next;
        InvalidateVisual();
    }

    private double X(double lufs) => (Math.Clamp(lufs, MinLufs, MaxLufs) - MinLufs) / (MaxLufs - MinLufs) * ActualWidth;

    protected override Size MeasureOverride(Size available) =>
        new(double.IsInfinity(available.Width) ? 200 : available.Width, Height);

    protected override void OnRender(DrawingContext dc)
    {
        double h = ActualHeight;
        dc.DrawRoundedRectangle(Theme.Track, null, new Rect(0, 0, ActualWidth, h), h / 2, h / 2);
        double x = X(_shown);
        if (x > 1) dc.DrawRoundedRectangle(Fill, null, new Rect(0, 0, x, h), h / 2, h / 2);
        if (Target is double t)
        {
            double tx = X(t);
            dc.DrawRoundedRectangle(Brushes.White, null, new Rect(tx - 1.5, -3, 3, h + 6), 1.5, 1.5);
        }
    }
}

/// <summary>Input and output loudness for the last 30 seconds, with the comfort band.</summary>
internal sealed class HistoryGraph : FrameworkElement
{
    private const double Top = -5, Bottom = -55;
    private float[] _input = Array.Empty<float>(), _output = Array.Empty<float>();
    private int _head;
    private double _target = -20;

    public HistoryGraph() { Height = 190; }

    public void Update(float[] input, float[] output, int head, double target)
    {
        _input = input;
        _output = output;
        _head = head;
        _target = target;
        InvalidateVisual();
    }

    private double Y(double lufs) => (Top - Math.Clamp(lufs, Bottom, Top)) / (Top - Bottom) * ActualHeight;

    protected override Size MeasureOverride(Size available) =>
        new(double.IsInfinity(available.Width) ? 300 : available.Width, double.IsNaN(Height) ? MinHeight : Height);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));

        // Comfort level: a faint dotted line, like a reference price.
        var dash = new Pen(Theme.TextFaint, 1) { DashStyle = new DashStyle(new double[] { 1, 4 }, 0), DashCap = PenLineCap.Round };
        dc.DrawLine(dash, new Point(0, Y(_target)), new Point(w, Y(_target)));

        Draw(dc, _input, new Pen(Theme.InputLine, 1.4) { LineJoin = PenLineJoin.Round }, w, null);
        var fill = new LinearGradientBrush(Color.FromArgb(0x40, Theme.AccentColor.R, Theme.AccentColor.G, Theme.AccentColor.B),
                                           Color.FromArgb(0x00, Theme.AccentColor.R, Theme.AccentColor.G, Theme.AccentColor.B), 90);
        fill.Freeze();
        Draw(dc, _output, new Pen(Theme.Accent, 2.2) { LineJoin = PenLineJoin.Round }, w, fill);
        dc.Pop();
    }

    private void Draw(DrawingContext dc, float[] data, Pen pen, double w, Brush? fill)
    {
        int n = data.Length;
        if (n < 2) return;
        double h = ActualHeight;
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
                float v = data[(_head + i) % n];
                var p = new Point(w * i / (n - 1), Y(v));
                if (v <= -69f) { CloseArea(); open = false; continue; }  // no audio: leave a gap
                if (!open)
                {
                    c.BeginFigure(p, false, false);
                    a.BeginFigure(p, true, true);
                    first = p;
                    open = true;
                }
                else
                {
                    c.LineTo(p, true, true);
                    a.LineTo(p, false, true);
                }
                last = p;
            }
            CloseArea();
        }
        line.Freeze();
        area.Freeze();
        if (fill is not null) dc.DrawGeometry(fill, null, area);
        dc.DrawGeometry(null, pen, line);
    }
}
