// SoundComfort - slider and on/off switch drawn directly, with keyboard and mouse wheel support.
// Copyright (c) icscodesings. All rights reserved.
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace SoundComfort.App.Controls;

internal sealed class ModernSlider : FrameworkElement
{
    private double _value;
    private bool _hover, _dragging;

    public ModernSlider(double min, double max, double step)
    {
        Minimum = min;
        Maximum = max;
        Step = step;
        Height = 26;
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
        _value = min;
    }

    public double Minimum { get; }
    public double Maximum { get; }
    public double Step { get; }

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

    private const double ThumbRadius = 8;

    private double Fraction => Maximum > Minimum ? (_value - Minimum) / (Maximum - Minimum) : 0;

    protected override Size MeasureOverride(Size available) =>
        new(double.IsInfinity(available.Width) ? 200 : available.Width, Height);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, cy = ActualHeight / 2;
        double left = ThumbRadius + 1, right = w - ThumbRadius - 1;
        double x = left + (right - left) * Fraction;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, ActualHeight));  // hit area
        dc.DrawRoundedRectangle(Theme.Track, null, new Rect(left, cy - 2, Math.Max(0, right - left), 4), 2, 2);
        if (x > left)
            dc.DrawRoundedRectangle(IsEnabled ? Theme.AccentGradient : Theme.TextFaint, null, new Rect(left, cy - 2, x - left, 4), 2, 2);
        double r = _dragging ? ThumbRadius + 1 : _hover ? ThumbRadius + 0.5 : ThumbRadius;
        if (IsKeyboardFocused) dc.DrawEllipse(Theme.AccentSoft, null, new Point(x, cy), r + 5, r + 5);
        dc.DrawEllipse(IsEnabled ? Theme.Text : Theme.TextMuted, new Pen(IsEnabled ? Theme.Accent : Theme.TextFaint, 2), new Point(x, cy), r - 1, r - 1);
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
        double left = ThumbRadius + 1, right = ActualWidth - ThumbRadius - 1;
        double f = right > left ? Math.Clamp((p.X - left) / (right - left), 0, 1) : 0;
        SetFromUser(Minimum + f * (Maximum - Minimum));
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
        if (!IsKeyboardFocusWithin && !IsMouseOver) return;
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

internal sealed class ToggleSwitch : FrameworkElement
{
    private bool _on, _hover;
    private double _knob;  // 0..1 animated position

    public ToggleSwitch(string name, double width = 46, double height = 26)
    {
        Width = width;
        Height = height;
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
        AutomationProperties.SetName(this, name);
    }

    /// <summary>Raised only for changes made by the user.</summary>
    public event Action<bool>? Toggled;

    public bool IsOn
    {
        get => _on;
        set
        {
            if (_on == value) return;
            _on = value;
            Animate();
        }
    }

    private void Animate()
    {
        double target = _on ? 1 : 0;
        if (!IsLoaded) { _knob = target; InvalidateVisual(); return; }
        var start = DateTime.UtcNow;
        double from = _knob;
        EventHandler? tick = null;
        tick = (_, _) =>
        {
            double t = Math.Min(1, (DateTime.UtcNow - start).TotalMilliseconds / 140);
            double ease = 1 - Math.Pow(1 - t, 3);
            _knob = from + (target - from) * ease;
            InvalidateVisual();
            if (t >= 1) CompositionTarget.Rendering -= tick;
        };
        CompositionTarget.Rendering += tick;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, r = h / 2;
        var track = new Rect(0, 0, w, h);
        if (IsKeyboardFocused)
            dc.DrawRoundedRectangle(null, new Pen(Theme.Accent, 2), new Rect(-3, -3, w + 6, h + 6), r + 3, r + 3);
        if (_knob > 0.01)
        {
            dc.PushOpacity(_knob);
            dc.DrawRoundedRectangle(Theme.AccentGradient, null, track, r, r);
            dc.Pop();
        }
        if (_knob < 0.99)
        {
            dc.PushOpacity(1 - _knob);
            dc.DrawRoundedRectangle(_hover ? Theme.RaisedPressed : Theme.Track, null, track, r, r);
            dc.Pop();
        }
        double kr = r - 4;
        double cx = r + (w - 2 * r) * _knob;
        dc.DrawEllipse(Brushes.White, null, new Point(cx, r), kr, kr);
        if (!IsEnabled) dc.DrawRoundedRectangle(Theme.Overlay, null, track, r, r);
    }

    private void Flip()
    {
        IsOn = !_on;
        Toggled?.Invoke(_on);
    }

    protected override void OnMouseEnter(MouseEventArgs e) { _hover = true; InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { _hover = false; InvalidateVisual(); }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        Focus();
        Flip();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is Key.Space or Key.Enter) { Flip(); e.Handled = true; }
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
}
