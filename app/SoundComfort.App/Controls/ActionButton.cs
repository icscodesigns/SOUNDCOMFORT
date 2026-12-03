// SoundComfort - flat buttons and chips that work with mouse, touch and keyboard.
// Copyright (c) icscodesings. All rights reserved.
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SoundComfort.App.Controls;

public enum ButtonKind { Normal, Primary, Ghost, Chip }

/// <summary>A rounded button drawn with the theme colours (no XAML templates needed).</summary>
internal class ActionButton : Border
{
    private readonly TextBlock _text;
    private readonly TextBlock? _icon;
    private readonly ButtonKind _kind;
    private bool _hover, _pressed, _selected;
    // Own brush so hover and press colours can fade instead of jumping.
    private readonly SolidColorBrush _bg = new(Colors.Transparent);

    public event Action? Click;
    /// <summary>Raised on press and release; used by the "hold to compare" button.</summary>
    public event Action<bool>? PressedChanged;

    public ActionButton(string text, ButtonKind kind = ButtonKind.Normal, string? icon = null)
    {
        _kind = kind;
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
        CornerRadius = new CornerRadius(kind == ButtonKind.Ghost ? 12 : 22);
        Background = _bg;
        Padding = kind == ButtonKind.Chip ? new Thickness(16, 8, 16, 8) : new Thickness(18, 9, 18, 9);
        BorderThickness = new Thickness(1);
        SnapsToDevicePixels = true;

        _text = Theme.Label(text, 13, null, FontWeights.SemiBold);
        _text.TextWrapping = TextWrapping.NoWrap;
        _text.VerticalAlignment = VerticalAlignment.Center;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        if (icon is not null)
        {
            _icon = Theme.Icon(icon, 14);
            _icon.Margin = new Thickness(0, 0, string.IsNullOrEmpty(text) ? 0 : 8, 0);
            row.Children.Add(_icon);
        }
        if (!string.IsNullOrEmpty(text)) row.Children.Add(_text);
        Child = row;
        AutomationProperties.SetName(this, string.IsNullOrEmpty(text) ? icon ?? "" : text);
        UpdateLook();
    }

    public string Text
    {
        get => _text.Text;
        set
        {
            _text.Text = value;
            _text.Visibility = value.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_icon is not null) _icon.Margin = new Thickness(0, 0, value.Length > 0 ? 8 : 0, 0);
            if (value.Length > 0) AutomationProperties.SetName(this, value);
        }
    }

    public bool IsSelected
    {
        get => _selected;
        set { _selected = value; UpdateLook(); }
    }

    protected override void OnMouseEnter(MouseEventArgs e) { _hover = true; UpdateLook(); }
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hover = false;
        if (_pressed && !IsMouseCaptured) SetPressed(false);
        UpdateLook();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!IsEnabled) return;
        Focus();
        CaptureMouse();
        SetPressed(true);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        bool inside = IsMouseOver;
        ReleaseMouseCapture();
        SetPressed(false);
        if (inside) Click?.Invoke();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (_pressed) SetPressed(false);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is Key.Space or Key.Enter && !e.IsRepeat) { SetPressed(true); e.Handled = true; }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.Key is Key.Space or Key.Enter && _pressed) { SetPressed(false); Click?.Invoke(); e.Handled = true; }
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        if (_pressed && !IsMouseCaptured) SetPressed(false);
        UpdateLook();
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => UpdateLook();

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsEnabledProperty) UpdateLook();
    }

    private void SetPressed(bool on)
    {
        if (_pressed == on) return;
        _pressed = on;
        UpdateLook();
        PressedChanged?.Invoke(on);
    }

    private void UpdateLook()
    {
        Brush bg, fg, border;
        switch (_kind)
        {
            case ButtonKind.Primary:
                // White pill with black text.
                bg = _pressed ? Theme.TextMuted : Theme.Text;
                fg = Theme.Background;
                border = Brushes.Transparent;
                Opacity = !IsEnabled ? 0.4 : _hover && !_pressed ? 0.9 : 1;
                break;
            case ButtonKind.Ghost:
                bg = _pressed ? Theme.RaisedPressed : _hover ? Theme.Raised : Brushes.Transparent;
                fg = _hover ? Theme.Text : Theme.TextMuted;
                border = Brushes.Transparent;
                Opacity = IsEnabled ? 1 : 0.4;
                break;
            case ButtonKind.Chip:
                // Selected: white pill with black text. Otherwise a dark pill.
                bg = _selected ? Theme.Text : _pressed ? Theme.RaisedPressed : _hover ? Theme.RaisedHover : Theme.Raised;
                fg = _selected ? Theme.Background : Theme.Text;
                border = Brushes.Transparent;
                Opacity = IsEnabled ? 1 : 0.4;
                break;
            default:
                bg = _pressed || _selected ? Theme.RaisedPressed : _hover ? Theme.RaisedHover : Theme.Raised;
                fg = _selected ? Theme.Accent : Theme.Text;
                border = Brushes.Transparent;
                Opacity = IsEnabled ? 1 : 0.4;
                break;
        }
        if (_kind is ButtonKind.Normal or ButtonKind.Chip && !_selected) border = Theme.CardBorder;
        if (IsKeyboardFocused) border = Theme.Accent;
        FadeTo(bg is SolidColorBrush sc ? sc.Color : Colors.Transparent);
        BorderBrush = border;
        _text.Foreground = fg;
        if (_icon is not null) _icon.Foreground = fg;
    }

    private void FadeTo(Color target)
    {
        if (!IsLoaded || !SystemParameters.ClientAreaAnimation)
        {
            _bg.BeginAnimation(SolidColorBrush.ColorProperty, null);
            _bg.Color = target;
            return;
        }
        var anim = new ColorAnimation(target, TimeSpan.FromMilliseconds(_pressed ? 60 : 140));
        _bg.BeginAnimation(SolidColorBrush.ColorProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }
}
