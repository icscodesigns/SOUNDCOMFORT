// SoundComfort - half-circle gauge that is also a slider: drag along the arc, wheel or arrow keys.
// Copyright (c) icscodesings. All rights reserved.
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace SoundComfort.App.Controls;

internal sealed class ArcSlider : FrameworkElement
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-ES");
    private const double Stroke = 12;
    private double _value;
    private bool _hover, _dragging;

    public ArcSlider(double min, double max, double step)
    {
        Minimum = min;
        Maximum = max;
        Step = step;
        _value = min;
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
        MinHeight = 120;
    }

    public double Minimum { get; }
    public double Maximum { get; }
    public double Step { get; }

    /// <summary>Text in the middle of the arc (the current value with its unit).</summary>
    public Func<double, string> Format { get; set; } = v => v.ToString("0.#", Es);
    /// <summary>Small labels under both ends of the arc.</summary>
    public string MinLabel { get; set; } = "";
    public string MaxLabel { get; set; } = "";
    /// <summary>Optional marker on the arc (for example where the sound is right now).</summary>
    public double? Marker { get; set; }
    /// <summary>Size of the value text relative to the radius.</summary>
    public double ValueScale { get; set; } = 0.36;

    /// <summary>Raised only for changes made by the user.</summary>
    public event Action<double>? ValueChanged;

    public double Value
    {
        get => _value;
        set
        {
            var v = Math.Clamp(value, Minimum, Maximum);
            if (v == _value) return;
            _value = v;
            InvalidateVisual();
        }
    }

    private double Fraction(double v) => Maximum > Minimum ? (Math.Clamp(v, Minimum, Maximum) - Minimum) / (Maximum - Minimum) : 0;

    // Geometry: centre at the bottom middle, arc over the top from left (min) to right (max).
    private double Radius => Math.Max(10, Math.Min(ActualWidth / 2 - Stroke, ActualHeight - Stroke - 22));
    private Point Center => new(ActualWidth / 2, Stroke / 2 + 4 + Radius);
    private Point At(double f, double r) { double a = Math.PI + f * Math.PI; return new Point(Center.X + r * Math.Cos(a), Center.Y + r * Math.Sin(a)); }

    protected override Size MeasureOverride(Size available)
    {
        double w = double.IsInfinity(available.Width) ? 220 : available.Width;
        double h = double.IsNaN(Height) ? Math.Clamp(Math.Min(w, 300) / 2 + 34, MinHeight, 200) : Height;
        return new Size(w, h);
    }

    private static Geometry Arc(Point c, double r, double f0, double f1)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            double a0 = Math.PI + f0 * Math.PI, a1 = Math.PI + f1 * Math.PI;
            ctx.BeginFigure(new Point(c.X + r * Math.Cos(a0), c.Y + r * Math.Sin(a0)), false, false);
            ctx.ArcTo(new Point(c.X + r * Math.Cos(a1), c.Y + r * Math.Sin(a1)), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }

    private FormattedText Text(string s, double size, Brush b, FontWeight weight, FontFamily? family = null) =>
        new(s, Es, FlowDirection.LeftToRight, new Typeface(family ?? Theme.Font, FontStyles.Normal, weight, FontStretches.Normal),
            size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));  // hit area
        var c = Center;
        double r = Radius, f = Fraction(_value);
        var round = PenLineCap.Round;
        dc.DrawGeometry(null, new Pen(Theme.Track, Stroke) { StartLineCap = round, EndLineCap = round }, Arc(c, r, 0, 1));
        if (f > 0.002)
            dc.DrawGeometry(null, new Pen(IsEnabled ? Theme.Accent : Theme.TextFaint, Stroke) { StartLineCap = round, EndLineCap = round }, Arc(c, r, 0, f));
        if (Marker is double m)
        {
            var p0 = At(Fraction(m), r - Stroke / 2 - 3);
            var p1 = At(Fraction(m), r + Stroke / 2 + 3);
            dc.DrawLine(new Pen(Theme.Text, 2.5) { StartLineCap = round, EndLineCap = round }, p0, p1);
        }
        double kr = Stroke / 2 + (_dragging ? 3 : _hover ? 2 : 1);
        var k = At(f, r);
        if (IsKeyboardFocused) dc.DrawEllipse(null, new Pen(Theme.TextMuted, 1.5), k, kr + 4, kr + 4);
        dc.DrawEllipse(IsEnabled ? Theme.Text : Theme.TextMuted, null, k, kr, kr);

        // The value shrinks until it fits inside the arc, so it is never cut off.
        double size = Math.Max(12, r * ValueScale);
        var brush = IsEnabled ? Theme.Text : Theme.TextMuted;
        var value = Text(Format(_value), size, brush, FontWeights.SemiBold, Theme.DisplayFont);
        double room = Math.Max(20, 2 * (r - Stroke) - 8);
        while (value.Width > room && size > 11)
        {
            size = Math.Max(11, size * room / value.Width - 0.5);
            value = Text(Format(_value), size, brush, FontWeights.SemiBold, Theme.DisplayFont);
        }
        dc.DrawText(value, new Point(c.X - value.Width / 2, c.Y - value.Height + 2));
        if (MinLabel.Length > 0)
        {
            var t = Text(MinLabel, 12, Theme.TextMuted, FontWeights.Normal);
            dc.DrawText(t, new Point(Math.Max(0, c.X - r - t.Width / 2), c.Y + Stroke / 2 + 2));
        }
        if (MaxLabel.Length > 0)
        {
            var t = Text(MaxLabel, 12, Theme.TextMuted, FontWeights.Normal);
            dc.DrawText(t, new Point(Math.Min(ActualWidth - t.Width, c.X + r - t.Width / 2), c.Y + Stroke / 2 + 2));
        }
    }

    private void SetFromUser(double v)
    {
        v = Math.Round((v - Minimum) / Step) * Step + Minimum;
        v = Math.Clamp(v, Minimum, Maximum);
        if (Math.Abs(v - _value) < 1e-9) return;
        _value = v;
        InvalidateVisual();
        ValueChanged?.Invoke(v);
    }

    private void SetFromPoint(Point p)
    {
        var c = Center;
        double dx = p.X - c.X, dy = p.Y - c.Y;
        double f;
        if (dy > 0 && Math.Abs(dx) > 1) f = dx < 0 ? 0 : 1;  // below the arc: nearest end
        else
        {
            double a = Math.Atan2(dy, dx);           // -π..0 over the top
            if (a > 0) a = dx < 0 ? -Math.PI : 0;
            f = (a + Math.PI) / Math.PI;
        }
        SetFromUser(Minimum + Math.Clamp(f, 0, 1) * (Maximum - Minimum));
    }

    protected override void OnMouseEnter(MouseEventArgs e) { _hover = true; InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { _hover = false; InvalidateVisual(); }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!IsEnabled) return;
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
        if (!IsEnabled) return;
        SetFromUser(_value + Math.Sign(e.Delta) * Step);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        double big = Math.Max(Step, (Maximum - Minimum) / 10);
        double? v = e.Key switch
        {
            Key.Left or Key.Down => _value - Step,
            Key.Right or Key.Up => _value + Step,
            Key.PageDown => _value - big,
            Key.PageUp => _value + big,
            Key.Home => Minimum,
            Key.End => Maximum,
            _ => null,
        };
        if (v is null) return;
        SetFromUser(v.Value);
        e.Handled = true;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsEnabledProperty) InvalidateVisual();
    }
}
