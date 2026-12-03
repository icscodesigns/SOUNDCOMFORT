// SoundComfort - colours, fonts and small building blocks shared by the whole interface.
// Copyright (c) icscodesings. All rights reserved.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SoundComfort.App;

internal static class Theme
{
    // Spatial look: a dim room glowing behind layers of frosted glass, white text, one green accent.
    public static readonly Color BackgroundColor = Rgb(0x0A, 0x11, 0x14);
    public static readonly Color AccentColor = Rgb(0x3D, 0xDC, 0x84);
    public static readonly Color Accent2Color = AccentColor;

    /// <summary>Solid dark tone: text on white pills and anything that must be opaque.</summary>
    public static readonly Brush Background = Freeze(new SolidColorBrush(BackgroundColor));
    /// <summary>The window backdrop: a dark room lit by a warm lamp, a teal glow and a blue screen.</summary>
    public static readonly Brush Room = BuildRoom();
    /// <summary>Glass panels: translucent white over the room, a brighter top edge like light on glass.</summary>
    public static readonly Brush Card = Freeze(new SolidColorBrush(White(0x12)));
    public static readonly Brush CardNear = Freeze(new SolidColorBrush(White(0x1D)));
    public static readonly Brush CardBorder = Freeze(new LinearGradientBrush(White(0x40), White(0x10), 90));
    public static readonly Brush GlassEdge = Freeze(new LinearGradientBrush(White(0x55), White(0x14), 90));
    public static readonly Brush Separator = Freeze(new SolidColorBrush(White(0x1C)));
    public static readonly Brush Raised = Freeze(new SolidColorBrush(White(0x1C)));
    public static readonly Brush RaisedHover = Freeze(new SolidColorBrush(White(0x2B)));
    public static readonly Brush RaisedPressed = Freeze(new SolidColorBrush(White(0x3A)));
    /// <summary>Opaque glass for floating read-outs and pop-ups, so text behind never shows through.</summary>
    public static readonly Brush Popup = Freeze(new SolidColorBrush(Color.FromArgb(0xF4, 0x17, 0x20, 0x24)));
    public static readonly Brush Track = Freeze(new SolidColorBrush(White(0x26)));
    public static readonly Brush Text = Freeze(new SolidColorBrush(Rgb(0xF4, 0xF7, 0xF6)));
    // Secondary text stays above 7:1 (muted) and 4.5:1 (faint) against the glass.
    public static readonly Brush TextMuted = Freeze(new SolidColorBrush(Rgb(0xC9, 0xCF, 0xCE)));
    public static readonly Brush TextFaint = Freeze(new SolidColorBrush(Rgb(0xA6, 0xAE, 0xAD)));
    public static readonly Brush Accent = Freeze(new SolidColorBrush(AccentColor));
    public static readonly Brush AccentText = Freeze(new SolidColorBrush(Rgb(0x7E, 0xF0, 0xB1)));
    public static readonly Brush AccentSoft = Freeze(new SolidColorBrush(Color.FromArgb(0x2E, AccentColor.R, AccentColor.G, AccentColor.B)));
    public static readonly Brush Violet = Accent;
    public static readonly Brush Warning = Freeze(new SolidColorBrush(Rgb(0xFF, 0xC2, 0x6B)));
    public static readonly Brush WarningSoft = Freeze(new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xB5, 0x47)));
    public static readonly Brush Danger = Freeze(new SolidColorBrush(Rgb(0xFF, 0x7A, 0x7E)));
    public static readonly Brush Overlay = Freeze(new SolidColorBrush(Color.FromArgb(0x99, 0x05, 0x08, 0x0A)));
    public static readonly Brush InputLine = Freeze(new SolidColorBrush(Color.FromArgb(0x99, 0xF4, 0xF7, 0xF6)));

    /// <summary>Arcs and the on switch: dark green to mint, left to right.</summary>
    public static readonly Brush AccentGradient = Freeze(new LinearGradientBrush(Rgb(0x1F, 0xB8, 0x6A), Rgb(0x7C, 0xF5, 0xB2), 0));

    private static Color White(byte alpha) => Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF);

    private static Brush BuildRoom()
    {
        var group = new DrawingGroup();
        var unit = new RectangleGeometry(new Rect(0, 0, 1, 1));
        group.Children.Add(new GeometryDrawing(new LinearGradientBrush(Rgb(0x14, 0x1C, 0x20), Rgb(0x07, 0x0B, 0x0D), 55), null, unit));
        void Glow(double x, double y, double rx, double ry, Color c, byte a)
        {
            var b = new RadialGradientBrush(Color.FromArgb(a, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B))
            {
                Center = new Point(x, y), GradientOrigin = new Point(x, y), RadiusX = rx, RadiusY = ry,
            };
            group.Children.Add(new GeometryDrawing(b, null, unit));
        }
        Glow(0.14, 0.18, 0.42, 0.48, Rgb(0xFF, 0xAA, 0x5A), 0x5C);   // lamp
        Glow(0.88, 0.12, 0.46, 0.52, Rgb(0x28, 0xA0, 0x96), 0x55);   // teal
        Glow(0.70, 0.95, 0.52, 0.56, Rgb(0x3C, 0x5A, 0xC8), 0x4A);   // screen
        Glow(0.30, 0.86, 0.36, 0.40, AccentColor, 0x26);
        group.Freeze();
        // Rendered once into a cached bitmap-sized brush; it never changes, so it costs nothing per frame.
        var brush = new DrawingBrush(group) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, 1, 1) };
        RenderOptions.SetCachingHint(brush, CachingHint.Cache);
        brush.Freeze();
        return brush;
    }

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
        Background = Popup,
        BorderBrush = GlassEdge,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(28),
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
