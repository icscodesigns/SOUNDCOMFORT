// SoundComfort - colours, fonts and small building blocks shared by the whole interface.
// Copyright (c) icscodesings. All rights reserved.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SoundComfort.App;

internal static class Theme
{
    // Black, white and one green accent: large numbers and lists instead of boxes.
    public static readonly Color BackgroundColor = Rgb(0x00, 0x00, 0x00);
    public static readonly Color AccentColor = Rgb(0x3C, 0xDC, 0x8C);
    public static readonly Color Accent2Color = AccentColor;

    public static readonly Brush Background = Freeze(new SolidColorBrush(BackgroundColor));
    public static readonly Brush Card = Freeze(new SolidColorBrush(Rgb(0x12, 0x12, 0x14)));
    public static readonly Brush CardBorder = Freeze(new SolidColorBrush(Rgb(0x22, 0x22, 0x26)));
    public static readonly Brush Separator = Freeze(new SolidColorBrush(Rgb(0x1E, 0x1E, 0x21)));
    public static readonly Brush Raised = Freeze(new SolidColorBrush(Rgb(0x1C, 0x1C, 0x1F)));
    public static readonly Brush RaisedHover = Freeze(new SolidColorBrush(Rgb(0x26, 0x26, 0x2A)));
    public static readonly Brush RaisedPressed = Freeze(new SolidColorBrush(Rgb(0x30, 0x30, 0x35)));
    public static readonly Brush Track = Freeze(new SolidColorBrush(Rgb(0x2C, 0x2C, 0x30)));
    public static readonly Brush Text = Freeze(new SolidColorBrush(Rgb(0xFF, 0xFF, 0xFF)));
    public static readonly Brush TextMuted = Freeze(new SolidColorBrush(Rgb(0x8E, 0x8E, 0x93)));
    public static readonly Brush TextFaint = Freeze(new SolidColorBrush(Rgb(0x5C, 0x5C, 0x62)));
    public static readonly Brush Accent = Freeze(new SolidColorBrush(AccentColor));
    public static readonly Brush AccentSoft = Freeze(new SolidColorBrush(Color.FromArgb(0x24, AccentColor.R, AccentColor.G, AccentColor.B)));
    public static readonly Brush Violet = Accent;
    public static readonly Brush Warning = Freeze(new SolidColorBrush(Rgb(0xFF, 0xB0, 0x40)));
    public static readonly Brush WarningSoft = Freeze(new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xB0, 0x40)));
    public static readonly Brush Danger = Freeze(new SolidColorBrush(Rgb(0xFF, 0x5A, 0x5F)));
    public static readonly Brush Overlay = Freeze(new SolidColorBrush(Color.FromArgb(0xC8, 0x00, 0x00, 0x00)));
    public static readonly Brush InputLine = Freeze(new SolidColorBrush(Rgb(0x5C, 0x5C, 0x62)));

    public static readonly Brush AccentGradient = Accent;

    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily DisplayFont = new("Segoe UI Variable Display, Segoe UI");
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    // Segoe Fluent Icons / MDL2 glyphs.
    public const string IconClose = "", IconMinimize = "", IconSpeaker = "", IconHeadphones = "",
        IconSettings = "", IconPlay = "", IconWarning = "", IconCheck = "", IconMinus = "",
        IconAdd = "", IconRefresh = "", IconInfo = "", IconMic = "", IconEar = "";

    /// <summary>Section title: large and bold, like a list header.</summary>
    public static TextBlock Section(string text) =>
        Label(text, 20, Text, FontWeights.Bold).With(t => { t.FontFamily = DisplayFont; t.Margin = new Thickness(0, 34, 0, 10); });

    /// <summary>Hairline between list rows.</summary>
    public static Border Hairline() => new() { Height = 1, Background = Separator, SnapsToDevicePixels = true };

    public static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);

    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public static TextBlock Label(string text, double size = 13, Brush? brush = null, FontWeight? weight = null) => new()
    {
        Text = text,
        FontFamily = Font,
        FontSize = size,
        Foreground = brush ?? Text,
        FontWeight = weight ?? FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap,
    };

    public static TextBlock Heading(string text) =>
        Label(text, 13, TextMuted, FontWeights.SemiBold).With(t => t.Margin = new Thickness(0, 0, 0, 10));

    public static TextBlock Icon(string glyph, double size = 14, Brush? brush = null) => new()
    {
        Text = glyph,
        FontFamily = IconFont,
        FontSize = size,
        Foreground = brush ?? Text,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static Border CardBox(UIElement child, Thickness? padding = null) => new()
    {
        Background = Card,
        BorderBrush = CardBorder,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(20),
        Padding = padding ?? new Thickness(20),
        Child = child,
    };

    public static T With<T>(this T element, Action<T> setup)
    {
        setup(element);
        return element;
    }

    public static StackPanel Row(params UIElement[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    public static StackPanel Column(params UIElement[] children)
    {
        var p = new StackPanel();
        foreach (var c in children) p.Children.Add(c);
        return p;
    }
}
