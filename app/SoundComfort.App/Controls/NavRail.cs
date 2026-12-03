// SoundComfort - floating navigation ornament: a glass pill with one button per section.
// Copyright (c) icscodesings. All rights reserved.
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SoundComfort.App.Controls;

/// <summary>
/// Vertical pill beside the window content (wide windows) or horizontal pill floating over the
/// bottom edge (narrow windows). Icons only when vertical, with the name in a tooltip; icon and
/// name when horizontal.
/// </summary>
internal sealed class NavRail : Border
{
    private readonly StackPanel _panel = new();
    private readonly List<NavItem> _items = new();
    private bool _horizontal;

    public event Action<int>? Selected;

    public NavRail()
    {
        Background = Theme.Card;
        BorderBrush = Theme.GlassEdge;
        BorderThickness = new Thickness(1);
        Padding = new Thickness(7);
        CornerRadius = new CornerRadius(36);
        Child = _panel;
        AutomationProperties.SetName(this, "Secciones");
        SetHorizontal(false);
    }

    public int Current { get; private set; }

    public void Add(string glyph, string name)
    {
        int index = _items.Count;
        var item = new NavItem(glyph, name);
        item.Click += () => Select(index);
        _items.Add(item);
        _panel.Children.Add(item);
        item.SetSelected(index == Current);
        item.SetLabelVisible(_horizontal);
    }

    public void Select(int index)
    {
        if (index < 0 || index >= _items.Count) return;
        Current = index;
        for (int i = 0; i < _items.Count; i++) _items[i].SetSelected(i == index);
        Selected?.Invoke(index);
    }

    public void SetHorizontal(bool horizontal)
    {
        _horizontal = horizontal;
        _panel.Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical;
        // A soft backing so the floating pill stays readable over the content scrolling under it.
        Background = horizontal ? Theme.Popup : Theme.Card;
        foreach (var i in _items) i.SetLabelVisible(horizontal);
    }

    private sealed class NavItem : Border
    {
        private readonly TextBlock _icon;
        private readonly TextBlock _label;
        private readonly SolidColorBrush _bg = new(Colors.Transparent);
        private readonly string _name;
        private bool _selected, _hover;

        public event Action? Click;

        public NavItem(string glyph, string name)
        {
            _name = name;
            Focusable = true;
            FocusVisualStyle = null;
            Cursor = Cursors.Hand;
            CornerRadius = new CornerRadius(26);
            MinWidth = 52;
            Height = 52;
            Margin = new Thickness(1);
            Background = _bg;
            BorderThickness = new Thickness(1.5);
            BorderBrush = Brushes.Transparent;
            _icon = Theme.Icon(glyph, 18, Theme.TextMuted);
            _icon.HorizontalAlignment = HorizontalAlignment.Center;
            _label = Theme.Label(name, 12, Theme.TextMuted, FontWeights.SemiBold);
            _label.TextWrapping = TextWrapping.NoWrap;
            _label.HorizontalAlignment = HorizontalAlignment.Center;
            _label.Margin = new Thickness(0, 2, 0, 0);
            Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _icon, _label } };
            AutomationProperties.SetName(this, name);
            ToolTip = name;
            ToolTipService.SetPlacement(this, System.Windows.Controls.Primitives.PlacementMode.Right);
            ToolTipService.SetInitialShowDelay(this, 150);
        }

        public void SetLabelVisible(bool on)
        {
            _label.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            Height = on ? 56 : 52;
            Padding = on ? new Thickness(10, 0, 10, 0) : new Thickness(0);
            ToolTipService.SetIsEnabled(this, !on);
        }

        public void SetSelected(bool on) { _selected = on; Update(); }

        protected override void OnMouseEnter(MouseEventArgs e) { _hover = true; Update(); }
        protected override void OnMouseLeave(MouseEventArgs e) { _hover = false; Update(); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { Click?.Invoke(); e.Handled = true; }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key is Key.Enter or Key.Space) { Click?.Invoke(); e.Handled = true; }
        }
        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => Update();
        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => Update();

        private void Update()
        {
            var target = _selected ? ((SolidColorBrush)Theme.RaisedPressed).Color : _hover ? ((SolidColorBrush)Theme.Raised).Color : Colors.Transparent;
            if (IsLoaded && SystemParameters.ClientAreaAnimation)
                _bg.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(target, TimeSpan.FromMilliseconds(160)), HandoffBehavior.SnapshotAndReplace);
            else { _bg.BeginAnimation(SolidColorBrush.ColorProperty, null); _bg.Color = target; }
            var fg = _selected || _hover ? Theme.Text : Theme.TextMuted;
            _icon.Foreground = fg;
            _label.Foreground = fg;
            BorderBrush = IsKeyboardFocused ? Theme.Accent : Brushes.Transparent;
            AutomationProperties.SetItemStatus(this, _selected ? "seleccionada" : "");
            AutomationProperties.SetName(this, _selected ? _name + " (sección actual)" : _name);
        }
    }
}
