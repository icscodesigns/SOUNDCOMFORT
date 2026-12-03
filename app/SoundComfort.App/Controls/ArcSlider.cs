// SoundComfort - ring gauge (270°) that is also a slider: drag along the arc, wheel or arrow keys.
// Copyright (c) icscodesings. All rights reserved.
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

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
        Shown = min;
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
    public double ValueScale { get; set; } = 0.42;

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
            if (_dragging) Jump(v); else Glide(v);
            InvalidateVisual();
        }
    }

    private double Fraction(double v) => Maximum > Minimum ? (Math.Clamp(v, Minimum, Maximum) - Minimum) / (Maximum - Minimum) : 0;

    // Geometry: a 270° ring open at the bottom. Fraction 0 is the lower left end, 1 the lower right end.
    // The value sits in the middle of the ring and the end labels sit right under each end.
    private const double Sweep = 270, Cos45 = 0.70710678;
    private double LabelRoom => MinLabel.Length > 0 || MaxLabel.Length > 0 ? 20 : 4;
    private double Radius => Math.Max(10, Math.Min(ActualWidth / 2 - Stroke - 2, (ActualHeight - Stroke - 4 - LabelRoom) / (1 + Cos45)));
    private Point Center => new(ActualWidth / 2, Stroke / 2 + 2 + Radius);
    private static double Angle(double f) => (-135 + f * Sweep) * Math.PI / 180;
    private Point At(double f, double r) { double a = Angle(f); return new Point(Center.X + r * Math.Sin(a), Center.Y - r * Math.Cos(a)); }

    protected override Size MeasureOverride(Size available)
    {
        double w = double.IsInfinity(available.Width) ? 220 : available.Width;
        double r = Math.Min(w, 280) / 2 - Stroke - 2;
        double h = double.IsNaN(Height) ? Math.Clamp(r * (1 + Cos45) + Stroke + 4 + LabelRoom, MinHeight, 260) : Height;
        return new Size(w, h);
    }

    private static Geometry Arc(Point c, double r, double f0, double f1)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            double a0 = Angle(f0), a1 = Angle(f1);
            ctx.BeginFigure(new Point(c.X + r * Math.Sin(a0), c.Y - r * Math.Cos(a0)), false, false);
            ctx.ArcTo(new Point(c.X + r * Math.Sin(a1), c.Y - r * Math.Cos(a1)), new Size(r, r), 0, (f1 - f0) * Sweep > 180,
                SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }

    private FormattedText Text(string s, double size, Brush b, FontWeight weight, FontFamily? family = null) =>
        new(s, Es, FlowDirection.LeftToRight, new Typeface(family ?? Theme.Font, FontStyles.Normal, weight, FontStretches.Normal),
            size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    // Shown position of the arc: eases towards Value when it changes from outside (profiles, tray),
    // follows the pointer exactly while the user drags.
    private static readonly DependencyProperty ShownProperty = DependencyProperty.Register(
        nameof(Shown), typeof(double), typeof(ArcSlider), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    private double Shown { get => (double)GetValue(ShownProperty); set => SetValue(ShownProperty, value); }

    private void Glide(double to)
    {
        if (!IsLoaded || !SystemParameters.ClientAreaAnimation)
        {
            BeginAnimation(ShownProperty, null);
            Shown = to;
            return;
        }
        var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(380)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        anim.Freeze();
        BeginAnimation(ShownProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }

    private void Jump(double to)
    {
        BeginAnimation(ShownProperty, null);
        Shown = to;
    }

    private static readonly Pen TrackPen = FreezePen(new Pen(Theme.Track, Stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    private static readonly Pen ValuePen = FreezePen(new Pen(Theme.AccentGradient, Stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    private static readonly Pen OffPen = FreezePen(new Pen(Theme.TextFaint, Stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    private static readonly Pen MarkerPen = FreezePen(new Pen(Theme.Text, 2.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    private static readonly Pen FocusPen = FreezePen(new Pen(Theme.Accent, 2));
    private static Pen FreezePen(Pen p) { p.Freeze(); return p; }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));  // hit area
        var c = Center;
        double r = Radius, f = Fraction(Shown);
        dc.DrawGeometry(null, TrackPen, Arc(c, r, 0, 1));
        if (f > 0.002) dc.DrawGeometry(null, IsEnabled ? ValuePen : OffPen, Arc(c, r, 0, f));
        if (Marker is double m)
            dc.DrawLine(MarkerPen, At(Fraction(m), r - Stroke / 2 - 4), At(Fraction(m), r + Stroke / 2 + 4));
        double kr = Stroke / 2 + (_dragging ? 3 : _hover ? 2 : 1);
        var k = At(f, r);
        if (IsKeyboardFocused) dc.DrawEllipse(null, FocusPen, k, kr + 4, kr + 4);
        dc.DrawEllipse(IsEnabled ? Theme.Text : Theme.TextMuted, null, k, kr, kr);

        // The value is centred in the ring and shrinks until it fits inside it, so it is never cut off.
        double size = Math.Max(12, r * ValueScale);
        var brush = IsEnabled ? Theme.Text : Theme.TextMuted;
        var weight = size > 40 ? FontWeights.Light : FontWeights.Medium;
        var value = Text(Format(_value), size, brush, weight, Theme.DisplayFont);
        double room = Math.Max(20, 2 * (r - Stroke) - 10);
        while (value.Width > room && size > 12)
        {
            size = Math.Max(12, size * room / value.Width - 0.5);
            value = Text(Format(_value), size, brush, weight, Theme.DisplayFont);
        }
        dc.DrawText(value, new Point(c.X - value.Width / 2, c.Y - value.Height / 2));

        // End labels: centred under each end of the ring.
        double labelTop = c.Y + r * Cos45 + Stroke / 2 + 3;
        if (MinLabel.Length > 0)
        {
            var t = Text(MinLabel, 12.5, Theme.TextFaint, FontWeights.Normal);
            double x = c.X - r * Cos45 - t.Width / 2;
            dc.DrawText(t, new Point(Math.Max(0, x), labelTop));
        }
        if (MaxLabel.Length > 0)
        {
            var t = Text(MaxLabel, 12.5, Theme.TextFaint, FontWeights.Normal);
            double x = c.X + r * Cos45 - t.Width / 2;
            dc.DrawText(t, new Point(Math.Min(ActualWidth - t.Width, x), labelTop));
        }
    }

    private void SetFromUser(double v)
    {
        v = Math.Round((v - Minimum) / Step) * Step + Minimum;
        v = Math.Clamp(v, Minimum, Maximum);
        if (Math.Abs(v - _value) < 1e-9) return;
        _value = v;
        if (_dragging) Jump(v); else Glide(v);
        InvalidateVisual();
        ValueChanged?.Invoke(v);
    }

    private void SetFromPoint(Point p)
    {
        var c = Center;
        double dx = p.X - c.X, dy = p.Y - c.Y;
        double a = Math.Atan2(dx, -dy) * 180 / Math.PI;  // 0 at the top, clockwise positive
        if (a > 135 || a < -135) a = dx < 0 ? -135 : 135;  // in the gap at the bottom: nearest end
        SetFromUser(Minimum + Math.Clamp((a + 135) / Sweep, 0, 1) * (Maximum - Minimum));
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
