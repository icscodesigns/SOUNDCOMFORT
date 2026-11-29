// SoundComfort - colours, fonts and small building blocks shared by the whole interface.
// Copyright (c) icscodesings. All rights reserved.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SoundComfort.App;

internal static class Theme
{
    public static readonly Color BackgroundColor = Rgb(0x0E, 0x10, 0x15);
    public static readonly Color AccentColor = Rgb(0x2E, 0xD3, 0xC6);
    public static readonly Color Accent2Color = Rgb(0x7B, 0x61, 0xFF);

    public static readonly Brush Background = Freeze(new SolidColorBrush(BackgroundColor));
    public static readonly Brush Card = Freeze(new SolidColorBrush(Rgb(0x17, 0x1A, 0x22)));
    public static readonly Brush CardBorder = Freeze(new SolidColorBrush(Rgb(0x24, 0x28, 0x33)));
    public static readonly Brush Raised = Freeze(new SolidColorBrush(Rgb(0x20, 0x24, 0x2E)));
    public static readonly Brush RaisedHover = Freeze(new SolidColorBrush(Rgb(0x2A, 0x2F, 0x3B)));
    public static readonly Brush RaisedPressed = Freeze(new SolidColorBrush(Rgb(0x33, 0x39, 0x47)));
    public static readonly Brush Track = Freeze(new SolidColorBrush(Rgb(0x2B, 0x30, 0x3C)));
    public static readonly Brush Text = Freeze(new SolidColorBrush(Rgb(0xF2, 0xF4, 0xF8)));
    public static readonly Brush TextMuted = Freeze(new SolidColorBrush(Rgb(0x9A, 0xA3, 0xB5)));
    public static readonly Brush TextFaint = Freeze(new SolidColorBrush(Rgb(0x63, 0x6B, 0x7D)));
    public static readonly Brush Accent = Freeze(new SolidColorBrush(AccentColor));
    public static readonly Brush AccentSoft = Freeze(new SolidColorBrush(Color.FromArgb(0x26, AccentColor.R, AccentColor.G, AccentColor.B)));
    public static readonly Brush Violet = Freeze(new SolidColorBrush(Accent2Color));
    public static readonly Brush Warning = Freeze(new SolidColorBrush(Rgb(0xFF, 0xB8, 0x4D)));
    public static readonly Brush WarningSoft = Freeze(new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xB8, 0x4D)));
    public static readonly Brush Danger = Freeze(new SolidColorBrush(Rgb(0xFF, 0x6B, 0x6B)));
    public static readonly Brush Overlay = Freeze(new SolidColorBrush(Color.FromArgb(0xB0, 0x06, 0x07, 0x0A)));
    public static readonly Brush InputLine = Freeze(new SolidColorBrush(Rgb(0xB4, 0xBC, 0xCC)));

    public static readonly Brush AccentGradient = Freeze(new LinearGradientBrush(AccentColor, Accent2Color, 0));

    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily DisplayFont = new("Segoe UI Variable Display, Segoe UI");
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    // Segoe Fluent Icons / MDL2 glyphs.
    public const string IconClose = "", IconMinimize = "", IconSpeaker = "", IconHeadphones = "",
        IconSettings = "", IconPlay = "", IconWarning = "", IconCheck = "", IconMinus = "",
        IconAdd = "", IconRefresh = "", IconInfo = "", IconMic = "", IconEar = "";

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
        Label(text.ToUpperInvariant(), 11, TextFaint, FontWeights.SemiBold).With(t => t.Margin = new Thickness(0, 0, 0, 10));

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
        CornerRadius = new CornerRadius(16),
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
