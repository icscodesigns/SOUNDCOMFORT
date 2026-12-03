// SoundComfort - main window.
// Copyright (c) icscodesings. All rights reserved.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using SoundComfort.App.Controls;
using SoundComfort.Core;
using SoundComfort.Core.Registration;

namespace SoundComfort.App;

internal sealed class MainWindow : Window
{
    private readonly ControlModel _model;
    private readonly EffectRegistrar _registrar;
    private readonly Func<string[], Task<Elevation.Result>> _runElevated;
    private readonly DispatcherTimer _timer;
    private IReadOnlyList<AudioEndpoint> _endpoints = Array.Empty<AudioEndpoint>();
    private DateTime _nextDeviceCheck = DateTime.MinValue;
    private bool _syncing;
    private EffectState _lastState = EffectState.Waiting;

    // Header and status.
    private readonly Ellipse _stateDot = new() { Width = 8, Height = 8, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _stateText = Theme.Label("", 13, Theme.TextMuted);
    private readonly TextBlock _headline = Theme.Label("", 22, Theme.Text, FontWeights.SemiBold);
    private readonly TextBlock _detail = Theme.Label("", 13, Theme.TextMuted);
    private readonly ToggleSwitch _power = new("Procesado activado", 52, 30);
    private readonly Border _banner = new() { Visibility = Visibility.Collapsed };

    // Comfort and profiles.
    private readonly ArcSlider _level = new(1, 10, 0.5);
    private readonly Dictionary<ProfileId, ActionButton> _chips = new();
    private readonly TextBlock _profileDescription = Theme.Label("", 12, Theme.TextMuted);

    // Live state.
    private readonly (Border Box, TextBlock Text) _voicePill = Pill(Theme.IconMic, "Voz");
    private readonly (Border Box, TextBlock Text) _gainPill = Pill(Theme.IconEar, "Ganancia");
    private readonly (Border Box, TextBlock Text) _peakPill = Pill(Theme.IconWarning, "Picos");
    private readonly InteractiveChart _loudness = new() { Min = -60, Max = 0, AxisFormat = v => $"{v:0}" };
    private readonly InteractiveChart _gainChart = new() { Style = ChartStyle.Bars, Min = -24, Max = 24, AxisFormat = v => v > 0 ? $"+{v:0} dB" : $"{v:0} dB" };
    private readonly InteractiveChart _voiceChart = new() { Min = 0, Max = 100, AxisFormat = v => $"{v:0} %" };

    // Fine adjustments.
    private readonly ArcSlider _intensity = new(0, 1, 0.05);
    private readonly ArcSlider _compression = new(0, 1, 0.05);
    private readonly ArcSlider _dialog = new(0, 1, 0.05);
    private readonly ArcSlider _volume = new(0, 100, 1);
    private readonly ArcSlider _maxBoost = new(0, 32, 1);
    private readonly ArcSlider _riseSpeed = new(0, 1, 0.05);
    private readonly TextBlock _maxBoostValue = Theme.Label("", 12, Theme.Accent, FontWeights.SemiBold);
    private readonly TextBlock _riseSpeedValue = Theme.Label("", 12, Theme.Accent, FontWeights.SemiBold);
    private readonly ArcSlider _ceiling = new(-6, -1, 0.5);
    private readonly ToggleSwitch _peaks = new("Protección de picos", 40, 22);
    private readonly TextBlock _intensityValue = Theme.Label("", 12, Theme.Accent, FontWeights.SemiBold);
    private readonly TextBlock _compressionValue = Theme.Label("", 12, Theme.Accent, FontWeights.SemiBold);
    private readonly TextBlock _dialogValue = Theme.Label("", 12, Theme.Accent, FontWeights.SemiBold);
    private readonly TextBlock _volumeValue = Theme.Label("", 12, Theme.Accent, FontWeights.SemiBold);
    private readonly TextBlock _ceilingValue = Theme.Label("", 12, Theme.Accent, FontWeights.SemiBold);

    private readonly ActionButton _compare = new("Mantén para oír el original", ButtonKind.Normal, Theme.IconHeadphones);
    // Volume log for tuning the presets.
    private readonly ActionButton _record = new("Grabar registro", ButtonKind.Normal, "\uE7C8");
    private readonly ActionButton _markLoud = new("Muy alto", ButtonKind.Chip);
    private readonly ActionButton _markQuiet = new("Muy bajo", ButtonKind.Chip);
    private readonly ActionButton _openLogs = new("Ver registros", ButtonKind.Ghost);
    private readonly TextBlock _recordStatus = Theme.Label("", 13, Theme.TextMuted);
    internal static string LogsFolder => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SoundComfort", "Registros");

    private readonly ActionButton _devicesButton = new("Dispositivos", ButtonKind.Ghost, Theme.IconSettings);

    // Overlay (devices, welcome).
    private readonly ScrollIndicator _scrollIndicator = new();
    private readonly Grid _overlay = new() { Visibility = Visibility.Collapsed, Background = Theme.Overlay };
    private readonly ContentControl _overlayContent = new() { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Stretch };

    public MainWindow(ControlModel model, IRegistryAccess registry, Func<string[], Task<Elevation.Result>> runElevated)
    {
        _model = model;
        _registrar = new EffectRegistrar(registry);
        _runElevated = runElevated;

        Title = "SoundComfort";
        // A normal window: resizable and maximizable. The layout switches to one column when narrow
        // and the content scrolls when it does not fit.
        Width = Math.Min(1240, SystemParameters.WorkArea.Width - 24);
        Height = Math.Min(860, Math.Max(480, SystemParameters.WorkArea.Height - 24));
        MinWidth = 380;
        MinHeight = 360;
        ResizeMode = ResizeMode.CanResize;
        SizeChanged += (_, e) => { ApplyLayout(e.NewSize.Width); _scrollIndicator.InvalidateVisual(); };
        StateChanged += (_, _) =>
        {
            // A maximized borderless window extends past the screen edge by the resize border.
            if (Content is FrameworkElement root) root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            if (_maximize is not null) _maximize.ToolTip = WindowState == WindowState.Maximized ? "Restaurar" : "Maximizar";
        };
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Theme.Room;
        FontFamily = Theme.Font;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 52,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(8),
            UseAeroCaptionButtons = false,
        });
        if (LoadLogo() is ImageSource logo) Icon = logo;

        Content = Build();
        WireEvents();
        SyncControls();
        RefreshDevices();
        RefreshMeters();

        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(100) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        _model.SettingsChanged += () => Dispatcher.BeginInvoke(SyncControls);

        if (!_model.Config.FirstRunCompleted) ShowWelcome();
        Loaded += (_, _) => { if (Content is UIElement c) Animate(c, UIElement.OpacityProperty, 0, 1, 260); };
    }

    /// <summary>Short eased animation, skipped when Windows has animations turned off.</summary>
    internal static void Animate(UIElement target, DependencyProperty property, double from, double to, int ms, int delayMs = 0)
    {
        if (!SystemParameters.ClientAreaAnimation) { target.BeginAnimation(property, null); return; }
        var anim = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        };
        anim.Freeze();
        target.BeginAnimation(property, anim);
    }

    // ---------------------------------------------------------------------------------------------
    // Layout

    private enum Section { All, Listen, Tune, Profiles, Record }
    private readonly Dictionary<UIElement, Section[]> _sections = new();
    private readonly NavRail _nav = new();
    private readonly ScrollViewer _scroller = new();
    private readonly Grid _body = new();

    private void AddTile(UIElement tile, int span4, int span3, int span2, params Section[] sections)
    {
        _tiles.Add(tile, span4, span3, span2);
        _sections[tile] = sections;
    }

    private UIElement Build()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(60) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var titleBar = BuildTitleBar();
        root.Children.Add(titleBar);

        // Glass tiles over the room. The navigation ornament chooses which ones show:
        // «Todo» shows every panel together, the other sections only their own.
        ConfigureGauges();
        // Spans for 4 / 3 / 2 columns (one column: everything stacked). A row that is not full
        // stretches its last tile, so no section leaves holes.
        AddTile(BuildLevelTile(), 1, 1, 2, Section.Listen);
        AddTile(BuildLoudnessTile(), 3, 2, 2, Section.Listen);
        AddTile(BuildGainTile(), 2, 1, 1, Section.Listen);
        AddTile(BuildVoiceTile(), 2, 2, 1, Section.Listen);
        AddTile(GaugeTile("Estabilidad del volumen", "Cuánto iguala el volumen entre escenas.", _intensity, Setting.Intensity), 1, 1, 1, Section.Tune);
        AddTile(GaugeTile("Claridad de las voces", "Cuánto realza los diálogos.", _dialog, Setting.Dialog), 1, 1, 1, Section.Tune);
        AddTile(GaugeTile("Subida máxima", "Lo máximo que sube lo que suena flojo.", _maxBoost, Setting.MaxBoost), 1, 1, 1, Section.Tune);
        AddTile(GaugeTile("Rapidez de subida", "Lo rápido que vuelven las voces.", _riseSpeed, Setting.RiseSpeed), 1, 1, 1, Section.Tune);
        AddTile(GaugeTile("Compresión", "Cuánto se acercan lo fuerte y lo flojo.", _compression, Setting.Compression), 1, 1, 1, Section.Tune);
        AddTile(GaugeTile("Volumen de salida", "Volumen final, sin tocar el de Windows.", _volume, Setting.Volume), 1, 1, 1, Section.Tune);
        AddTile(BuildPeaksTile(), 2, 1, 2, Section.Tune);
        AddTile(BuildRecordTile(), 2, 2, 2, Section.Record);
        AddTile(BuildProfilesTile(), 4, 3, 2, Section.Profiles);

        _banner.Margin = new Thickness(0, 0, 0, 16);
        // Centred column with a maximum width, so very wide windows do not stretch the tiles.
        var content = new StackPanel { Margin = new Thickness(0, 2, 0, 24), MaxWidth = 1480, Children = { _banner, _tiles } };
        _scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        _scroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        _scroller.Focusable = false;
        _scroller.CanContentScroll = false;
        _scroller.Content = content;
        _scroller.ScrollChanged += (_, _) => _scrollIndicator.Update(_scroller);

        _nav.Add("\uE8A9", "Todo");
        _nav.Add(Theme.IconHeadphones, "Escuchar");
        _nav.Add("\uE9E9", "Ajustes");
        _nav.Add("\uE734", "Perfiles");
        _nav.Add("\uE7C8", "Registro");
        _nav.Selected += i => ShowSection((Section)i);

        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(_body, 1);
        _body.Children.Add(_nav);
        Grid.SetColumn(_scroller, 1);
        _body.Children.Add(_scroller);
        _scrollIndicator.HorizontalAlignment = HorizontalAlignment.Right;
        _scrollIndicator.Margin = new Thickness(0, 4, 4, 8);
        Grid.SetColumn(_scrollIndicator, 1);
        _body.Children.Add(_scrollIndicator);
        root.Children.Add(_body);

        _overlay.Children.Add(new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Content = _overlayContent,
        });
        Grid.SetRowSpan(_overlay, 2);
        root.Children.Add(_overlay);
        ApplyLayout(Width);
        return root;
    }

    /// <summary>Shows the tiles of one section (or all of them) and lets them rise into place.</summary>
    private void ShowSection(Section section)
    {
        int order = 0;
        foreach (UIElement tile in _tiles.Children)
        {
            bool on = section == Section.All || Array.IndexOf(_sections[tile], section) >= 0;
            tile.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on) Rise(tile, order++);
        }
        _scroller.ScrollToTop();
        RefreshCharts();
    }

    private static void Rise(UIElement tile, int order)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        if (tile.RenderTransform is not TranslateTransform move)
        {
            move = new TranslateTransform();
            tile.RenderTransform = move;
        }
        int delay = Math.Min(order, 8) * 30;
        Animate(tile, UIElement.OpacityProperty, 0, 1, 320, delay);
        var slide = new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(420))
        {
            BeginTime = TimeSpan.FromMilliseconds(delay),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        };
        slide.Freeze();
        move.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    internal ScrollViewer MainScroller => _scroller;

    /// <summary>Self-test: shows one section (0 = Todo … 4 = Registro).</summary>
    internal void ShowSectionForTest(int index) => _nav.Select(index);

    private readonly TileGrid _tiles = new();
    private ActionButton? _maximize;

    /// <summary>4, 3, 2 or 1 columns depending on the width; any window proportion works (the rest scrolls).</summary>
    private void ApplyLayout(double width)
    {
        if (double.IsNaN(width)) return;
        // Wide: the ornament stands to the left of the content. Narrow: it floats over the bottom edge.
        bool narrow = width < 720;
        double content = narrow ? width : width - 92;
        _tiles.Columns = content >= 1180 ? 4 : content >= 860 ? 3 : content >= 540 ? 2 : 1;
        _tiles.Gap = width < 480 ? 12 : 16;
        _nav.SetHorizontal(narrow);
        // Very narrow: the title bar keeps the essentials (the device names stay in «Dispositivos»).
        bool tight = width < 560;
        if (_statePill is not null) _statePill.Visibility = tight ? Visibility.Collapsed : Visibility.Visible;
        _devicesButton.Text = tight ? "" : "Dispositivos";
        System.Windows.Automation.AutomationProperties.SetName(_devicesButton, "Dispositivos");
        _devicesButton.ToolTip = tight ? "Dispositivos y opciones" : null;
        if (narrow)
        {
            Grid.SetColumn(_nav, 1);
            _nav.HorizontalAlignment = HorizontalAlignment.Center;
            _nav.VerticalAlignment = VerticalAlignment.Bottom;
            _nav.Margin = new Thickness(12, 0, 12, 14);
            Panel.SetZIndex(_nav, 2);
            _scroller.Padding = new Thickness(width < 480 ? 10 : 16, 0, width < 480 ? 10 : 16, 84);
        }
        else
        {
            Grid.SetColumn(_nav, 0);
            _nav.HorizontalAlignment = HorizontalAlignment.Center;
            _nav.VerticalAlignment = VerticalAlignment.Top;
            _nav.Margin = new Thickness(18, 4, 18, 0);
            _scroller.Padding = new Thickness(0, 0, 20, 0);
        }
    }

    /// <summary>
    /// A glass tile: the title on the left with an ⓘ beside it. Everything that explains the panel
    /// (what it shows, what moving it does) lives behind the ⓘ, so the panel shows only the control.
    /// </summary>
    private Border Tile(string title, string? subtitle, UIElement body, Setting? info = null, string? infoText = null,
                        bool near = false, Setting? info2 = null)
    {
        var label = Theme.Label(title, 15, Theme.Text, FontWeights.SemiBold);
        label.FontFamily = Theme.DisplayFont;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.TextTrimming = TextTrimming.None;
        var titleRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        titleRow.Children.Add(label);
        var icon = InfoIcon(title, subtitle, info, info2, infoText);
        icon.Margin = new Thickness(4, 0, 0, 0);
        titleRow.Children.Add(icon);
        DockPanel.SetDock(titleRow, Dock.Top);
        var tile = new Border
        {
            Background = near ? Theme.CardNear : Theme.Card,
            BorderBrush = Theme.CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(24),
            Padding = new Thickness(18, 12, 18, 16),
            Child = new DockPanel { Children = { titleRow, body } },
        };
        return tile;
    }

    private readonly Dictionary<Setting, string> _help = new();
    private readonly List<(TextBlock Text, string Intro, Setting[] Settings, string? Fixed)> _infoTexts = new();
    private readonly List<ToolTip> _infoTips = new();

    /// <summary>ⓘ beside a title: hover, click or Enter shows the panel's explanation in a glass card.</summary>
    private FrameworkElement InfoIcon(string title, string? intro, Setting? s1, Setting? s2, string? fixedText)
    {
        var text = Theme.Label("", 13.5, Theme.Text);
        text.LineHeight = 20;
        text.MaxWidth = 340;
        var settings = new List<Setting>();
        if (s1 is Setting a) settings.Add(a);
        if (s2 is Setting b) settings.Add(b);
        _infoTexts.Add((text, intro ?? "", settings.ToArray(), fixedText));
        ComposeInfo(_infoTexts.Count - 1);
        var card = new Border
        {
            Background = Theme.Popup,
            BorderBrush = Theme.GlassEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(14, 11, 14, 12),
            Child = text,
        };
        var tip = new ToolTip
        {
            Content = card,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HasDropShadow = false,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            VerticalOffset = 4,
        };
        _infoTips.Add(tip);
        var glyph = Theme.Icon("\uE946", 15, Theme.TextMuted);
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        var icon = new Border
        {
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(1.5),
            BorderBrush = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
            Child = glyph,
            ToolTip = tip,
            Focusable = true,
            FocusVisualStyle = null,
        };
        System.Windows.Automation.AutomationProperties.SetName(icon, "Información sobre " + title);
        System.Windows.Automation.AutomationProperties.SetHelpText(icon, text.Text);
                ToolTipService.SetInitialShowDelay(icon, 120);
        ToolTipService.SetShowDuration(icon, 60000);
        icon.MouseEnter += (_, _) => { glyph.Foreground = Theme.Text; icon.Background = Theme.Raised; };
        icon.MouseLeave += (_, _) => { glyph.Foreground = Theme.TextMuted; icon.Background = Brushes.Transparent; };
        icon.GotKeyboardFocus += (_, _) => icon.BorderBrush = Theme.Accent;
        icon.LostKeyboardFocus += (_, _) => { icon.BorderBrush = Brushes.Transparent; tip.IsOpen = false; };
        icon.MouseLeftButtonUp += (_, _) => tip.IsOpen = !tip.IsOpen;
        icon.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { tip.IsOpen = !tip.IsOpen; e.Handled = true; } };
        tip.Opened += (_, _) => System.Windows.Automation.AutomationProperties.SetHelpText(icon, text.Text);
        return icon;
    }

    /// <summary>The ⓘ text: what the panel is for, then where each setting is now and what moving it does.</summary>
    private void ComposeInfo(int i)
    {
        var (text, intro, settings, fixedText) = _infoTexts[i];
        var parts = new List<string>();
        if (intro.Length > 0) parts.Add(intro);
        foreach (var st in settings) if (_help.TryGetValue(st, out var h) && h.Length > 0) parts.Add(h);
        if (fixedText is not null) parts.Add(fixedText);
        text.Text = string.Join("\n\n", parts);
    }

    private Border? _statePill;

    private UIElement BuildTitleBar()
    {
        var bar = new DockPanel { Margin = new Thickness(20, 0, 8, 0), LastChildFill = true };
        var logo = new Image { Source = LoadLogo(), Width = 28, Height = 28, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        DockPanel.SetDock(logo, Dock.Left);
        bar.Children.Add(logo);
        var name = Theme.Label("SoundComfort", 15, Theme.Text, FontWeights.SemiBold);
        name.FontFamily = Theme.DisplayFont;
        name.TextWrapping = TextWrapping.NoWrap;
        name.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(name, Dock.Left);
        bar.Children.Add(name);

        var min = new ActionButton("", ButtonKind.Ghost, Theme.IconMinimize) { Width = 44, Height = 36, Padding = new Thickness(0) };
        min.Click += () => WindowState = WindowState.Minimized;
        var close = new ActionButton("", ButtonKind.Ghost, Theme.IconClose) { Width = 44, Height = 36, Padding = new Thickness(0) };
        close.Click += Close;
        close.ToolTip = "Cerrar (SoundComfort sigue funcionando en la bandeja)";
        foreach (var b in new[] { min, close }) WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        _devicesButton.Margin = new Thickness(0, 0, 8, 0);
        _devicesButton.Padding = new Thickness(12, 6, 14, 6);
        WindowChrome.SetIsHitTestVisibleInChrome(_devicesButton, true);
        _maximize = new ActionButton("", ButtonKind.Ghost, "") { Width = 44, Height = 36, Padding = new Thickness(0), ToolTip = "Maximizar" };
        _maximize.Click += () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        WindowChrome.SetIsHitTestVisibleInChrome(_maximize, true);
        var buttons = Theme.Row(_devicesButton, min, _maximize, close);
        buttons.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(buttons, Dock.Right);
        bar.Children.Add(buttons);

        _stateText.TextWrapping = TextWrapping.NoWrap;
        _stateText.VerticalAlignment = VerticalAlignment.Center;
        _stateDot.VerticalAlignment = VerticalAlignment.Center;
        var state = new Border
        {
            Background = Theme.Raised,
            BorderBrush = Theme.CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(10, 4, 12, 5),
            Margin = new Thickness(14, 0, 12, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Child = Theme.Row(_stateDot, _stateText),
        };
        _statePill = state;
        bar.Children.Add(state);
        return bar;
    }

    private static readonly System.Globalization.CultureInfo Es = System.Globalization.CultureInfo.GetCultureInfo("es-ES");

    private void ConfigureGauges()
    {
        _level.Format = v => v.ToString("0.#", Es);
        _level.MinLabel = "1";
        _level.MaxLabel = "10";
        _level.ValueScale = 0.62;
        _intensity.Format = v => $"{v * 100:0} %";
        _intensity.MinLabel = "Natural"; _intensity.MaxLabel = "Estable";
        _dialog.Format = v => $"{v * 100:0} %";
        _dialog.MinLabel = "Original"; _dialog.MaxLabel = "Voz clara";
        _maxBoost.Format = v => $"+{v:0} dB";
        _maxBoost.MinLabel = "0"; _maxBoost.MaxLabel = "+32";
        _riseSpeed.Format = v => $"{v * 100:0} %";
        _riseSpeed.MinLabel = "Lenta"; _riseSpeed.MaxLabel = "Rápida";
        _compression.Format = v => Scales.CompressionWord((float)v);
        _compression.ValueScale = 0.36;
        _compression.MinLabel = "Natural"; _compression.MaxLabel = "Intensa";
        _volume.Format = v => $"{v:0} %";
        _volume.MinLabel = "0"; _volume.MaxLabel = "100";
        _ceiling.Format = v => $"{v:0.0} dB".Replace("-", "−");
        _ceiling.MinLabel = "−6"; _ceiling.MaxLabel = "−1";
        _ceiling.ValueScale = 0.38;
    }

    /// <summary>The comfort level as a half-circle gauge, − on/off +, and what happens now.</summary>
    private UIElement BuildLevelTile()
    {
        System.Windows.Automation.AutomationProperties.SetName(_level, "Nivel de confort");
        _level.Height = 200;
        _level.MaxWidth = 280;
        var minus = RoundButton(Theme.IconMinus, "Bajar nivel");
        minus.Click += () => _model.SetComfortLevel(_model.ComfortLevel - 0.5f);
        var plus = RoundButton(Theme.IconAdd, "Subir nivel");
        plus.Click += () => _model.SetComfortLevel(_model.ComfortLevel + 0.5f);
        _power.ToolTip = $"Activar o desactivar ({_model.Config.Hotkey})";
        _power.VerticalAlignment = VerticalAlignment.Center;
        _power.Margin = new Thickness(16, 0, 16, 0);
        var controls = Theme.Row(minus, _power, plus);
        controls.HorizontalAlignment = HorizontalAlignment.Center;
        controls.Margin = new Thickness(0, 4, 0, 10);

        _headline.FontSize = 15;
        _headline.Margin = new Thickness(0, 0, 0, 4);
        _headline.TextAlignment = TextAlignment.Center;
        var live = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var p in new[] { _gainPill.Box, _voicePill.Box, _peakPill.Box }) live.Children.Add(p);
        _detail.TextAlignment = TextAlignment.Center;
        _detail.Margin = new Thickness(0, 2, 0, 0);
        return Tile("Nivel de confort", "Tu volumen ideal, del 1 al 10; la raya blanca del arco es cómo suena ahora. " +
            $"Arrastra por el arco, usa la rueda o las flechas. El interruptor activa o desactiva el procesado ({_model.Config.Hotkey}).",
            Theme.Column(_level, controls, _headline, live, _detail), Setting.Comfort, near: true);
    }

    private HistoryRange _range = HistoryRange.Seconds30;
    private readonly Dictionary<HistoryRange, ActionButton> _rangeChips = new();

    private UIElement RangePills()
    {
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (r, label) in new[] { (HistoryRange.Seconds30, "30 s"), (HistoryRange.Minutes5, "5 min"), (HistoryRange.Minutes30, "30 min") })
        {
            var chip = new ActionButton(label, ButtonKind.Chip) { Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(3, 0, 3, 6), IsSelected = r == _range };
            chip.Click += () =>
            {
                _range = r;
                foreach (var (k, c) in _rangeChips) c.IsSelected = k == r;
                RefreshCharts();
            };
            _rangeChips[r] = chip;
            row.Children.Add(chip);
        }
        return row;
    }

    private UIElement BuildLoudnessTile()
    {
        _loudness.MinHeight = 150;
        _loudness.Height = double.NaN;
        _loudness.ReferenceLabel = "tu nivel";
        _compare.ToolTip = "Mientras lo mantienes oyes el sonido sin procesar, al mismo volumen, para notar la diferencia";
        _compare.Padding = new Thickness(14, 6, 16, 6);
        _compare.Margin = new Thickness(6, 0, 6, 6);
        var foot = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
        foot.Children.Add(RangePills());
        foot.Children.Add(_compare);
        var body = new DockPanel();
        DockPanel.SetDock(foot, Dock.Bottom);
        body.Children.Add(foot);
        body.Children.Add(_loudness);
        var legend = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        legend.Children.Add(Theme.Row(LegendLine(Theme.InputLine), Theme.Label("Lo que llega", 13, Theme.TextMuted)).With(r => r.Margin = new Thickness(0, 0, 16, 0)));
        legend.Children.Add(Theme.Row(LegendLine(Theme.Accent), Theme.Label("Lo que oyes", 13, Theme.TextMuted)));
        foreach (StackPanel r in legend.Children) foreach (UIElement c in r.Children) if (c is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(legend, Dock.Top);
        body.Children.Insert(0, legend);
        return Tile("Sonoridad: original y resultado", "Gris: lo que llega. Verde: lo que oyes.", body, infoText:
            "Pasa el ratón por la gráfica para ver cada momento y sus valores.\n" +
            "La línea de puntos es tu nivel de confort: la línea verde debería quedarse cerca de ella aunque la gris suba y baje.\n" +
            "Elige ver los últimos 30 segundos, 5 minutos o 30 minutos.\n" +
            "Mantén «Oír el original» para escuchar la diferencia al mismo volumen.");
    }

    private UIElement BuildGainTile()
    {
        _gainChart.MinHeight = 110;
        return Tile("Ajuste aplicado", null, _gainChart, infoText:
            "Cuántos decibelios sube o baja SoundComfort en cada momento.\n" +
            "Barras verdes hacia arriba: está subiendo escenas o voces flojas.\n" +
            "Barras blancas hacia abajo: está bajando explosiones o música fuerte.\n" +
            "Si ves barras verdes muy altas cuando una voz te suena demasiado fuerte, baja «Subida máxima».");
    }

    private UIElement BuildVoiceTile()
    {
        _voiceChart.MinHeight = 110;
        _voiceChart.Reference = 60;
        _voiceChart.ReferenceLabel = "diálogo";
        return Tile("Voz detectada", null, _voiceChart, infoText:
            "Lo seguro que está SoundComfort de que alguien habla (0 a 100 %).\n" +
            "Por encima de la línea de puntos trata el sonido como diálogo: lo sube antes y lo realza.\n" +
            "Si en tus películas casi nunca pasa de la línea, sube «Rapidez de subida» para que reconozca antes las voces.");
    }

    private static readonly ChartSeries[] LoudnessSeries =
    {
        new("Original", Theme.InputLine, 1.4, false, v => Lufs(v)),
        new("Con SoundComfort", Theme.Accent, 2.2, true, v => Lufs(v)),
    };
    private static readonly ChartSeries[] GainSeries =
    {
        new("Ajuste", Theme.Accent, 1, false, v => $"{(v >= 0 ? "+" : "−")}{Math.Abs(v).ToString("0.0", Es)} dB"),
    };
    private static readonly ChartSeries[] VoiceSeries =
    {
        new("Voz", Theme.Accent, 2, true, v => $"{v:0} %"),
    };

    private void RefreshCharts()
    {
        if (!_loudness.IsVisible && !_gainChart.IsVisible && !_voiceChart.IsVisible) return;
        var h = _model.History;
        _loudness.Reference = _model.Settings.TargetLufs;
        _loudness.Update(LoudnessSeries, new[] { h.Series(_range, MeterHistory.Input), h.Series(_range, MeterHistory.Output) }, _range);
        _gainChart.Update(GainSeries, new[] { h.Series(_range, MeterHistory.Gain) }, _range);
        _voiceChart.Update(VoiceSeries, new[] { h.Series(_range, MeterHistory.Voice) }, _range);
    }

    private readonly WrapPanel _profileChips = new();
    private readonly TextBox _presetName = new();
    private readonly ActionButton _savePreset = new("Guardar", ButtonKind.Primary);
    private readonly TextBlock _presetHint = Theme.Label("", 12, Theme.TextMuted);

    /// <summary>Built-in profiles and the user's own as pills; save the current settings by name.</summary>
    private UIElement BuildProfilesTile()
    {
        _profileDescription.FontSize = 13;
        _profileDescription.Margin = new Thickness(0, 2, 0, 12);
        _profileDescription.TextAlignment = TextAlignment.Center;
        _profileChips.HorizontalAlignment = HorizontalAlignment.Center;
        _presetHint.TextAlignment = TextAlignment.Center;

        _presetName.FontFamily = Theme.Font;
        _presetName.FontSize = 14;
        _presetName.Foreground = Theme.Text;
        _presetName.CaretBrush = Theme.Text;
        _presetName.Background = Brushes.Transparent;
        _presetName.BorderThickness = new Thickness(0);
        _presetName.Padding = new Thickness(0, 6, 0, 6);
        _presetName.VerticalContentAlignment = VerticalAlignment.Center;
        _presetName.MaxLength = ControlModel.MaxPresetName;
        _presetName.ToolTip = "Nombre para tus ajustes actuales";
        System.Windows.Automation.AutomationProperties.SetName(_presetName, "Nombre del perfil");
        _presetName.KeyDown += (_, e) => { if (e.Key == Key.Enter) SavePreset(); };
        _savePreset.Margin = new Thickness(10, 0, 0, 0);
        _savePreset.Click += SavePreset;

        var placeholder = Theme.Label("Nombre para guardar…", 14, Theme.TextFaint);
        placeholder.TextWrapping = TextWrapping.NoWrap;
        placeholder.IsHitTestVisible = false;
        placeholder.VerticalAlignment = VerticalAlignment.Center;
        _presetName.TextChanged += (_, _) => placeholder.Visibility = _presetName.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var nameBox = new Grid { Children = { _presetName, placeholder } };
        var field = new Border
        {
            Background = Theme.Raised,
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(18, 2, 18, 2),
            Child = nameBox,
        };
        var saveRow = new DockPanel { Children = { _savePreset.With(b => DockPanel.SetDock(b, Dock.Right)), field } };
        _presetHint.Margin = new Thickness(0, 8, 0, 0);
        RebuildProfileChips();
        return Tile("Perfiles", "Ajustes listos para cada uso, y los tuyos.", Theme.Column(_profileChips, _profileDescription, saveRow, _presetHint), infoText:
            "Pulsa un perfil para aplicarlo al momento.\n" +
            "Si mueves cualquier ajuste, pasa a «Personalizado».\n" +
            "Para guardar tus ajustes actuales escribe un nombre y pulsa Guardar (o Enter). Si repites un nombre, se actualiza.\n" +
            "Tus perfiles llevan una estrella; la ✕ los borra.");
    }

    private void SavePreset()
    {
        var name = ControlModel.CleanPresetName(_presetName.Text);
        if (name is null) { _presetHint.Text = "Escribe un nombre para guardar tus ajustes actuales."; return; }
        bool replacing = _model.UserPresets.Any(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase));
        if (!_model.SavePreset(name))
        {
            _presetHint.Text = $"Puedes guardar hasta {ControlModel.MaxPresets} perfiles. Borra alguno con la ✕.";
            return;
        }
        _presetName.Text = "";
        _presetHint.Text = replacing ? $"«{name}» actualizado con los ajustes actuales." : $"Guardado «{name}». Pulsa su nombre para volver a él.";
    }

    /// <summary>The built-in profiles, then the user's own with a star and a small ✕.</summary>
    private void RebuildProfileChips()
    {
        _profileChips.Children.Clear();
        _chips.Clear();
        var s = _model.Settings;
        foreach (var p in Profiles.All)
        {
            var chip = new ActionButton(p.Name, ButtonKind.Chip)
            {
                Margin = new Thickness(4, 0, 4, 8), ToolTip = p.Description, IsSelected = p.Id == s.Profile && s.PresetName is null,
            };
            chip.Click += () => _model.SelectProfile(p.Id);
            _chips[p.Id] = chip;
            _profileChips.Children.Add(chip);
        }
        foreach (var p in _model.UserPresets)
        {
            var name = p.Name;
            var chip = new ActionButton(name, ButtonKind.Chip, "")
            {
                IsSelected = name == s.PresetName, ToolTip = "Tu perfil guardado", Margin = new Thickness(4, 0, 0, 8),
            };
            chip.Click += () => _model.ApplyPreset(name);
            var del = new ActionButton("", ButtonKind.Ghost, Theme.IconClose)
            {
                Width = 28, Height = 28, Padding = new Thickness(0), Margin = new Thickness(0, 0, 4, 8), ToolTip = $"Borrar «{name}»",
                VerticalAlignment = VerticalAlignment.Center,
            };
            System.Windows.Automation.AutomationProperties.SetName(del, $"Borrar {name}");
            del.Click += () => { _model.DeletePreset(name); _presetHint.Text = $"Borrado «{name}»."; };
            _profileChips.Children.Add(Theme.Row(chip, del));
        }
        _chipsKey = ChipsKey();
    }

    private string _chipsKey = "";
    private string ChipsKey() => string.Join("\n", _model.UserPresets.Select(x => x.Name)) + "|" + _model.Settings.PresetName + "|" + _model.Settings.Profile;

    /// <summary>A tile with one half-circle gauge; the explanation lives behind the ⓘ.</summary>
    private UIElement GaugeTile(string title, string subtitle, ArcSlider gauge, Setting setting)
    {
        System.Windows.Automation.AutomationProperties.SetName(gauge, title);
        gauge.Height = 156;
        gauge.MaxWidth = 220;
        return Tile(title, subtitle, gauge, setting);
    }

    /// <summary>Puts the explanation of a setting in its ⓘ: where it is now, then each direction.</summary>
    private void SetHelp(Setting s, string full)
    {
        var lines = full.Split('\n');
        var nowLine = lines.LastOrDefault(l => l.StartsWith("Ahora")) ?? "";
        var text = string.Join("\n", new[] { nowLine }.Concat(lines.Where(l => l != nowLine)).Where(l => l.Length > 0));
        if (_help.TryGetValue(s, out var old) && old == text) return;
        _help[s] = text;
        for (int i = 0; i < _infoTexts.Count; i++)
            if (Array.IndexOf(_infoTexts[i].Settings, s) >= 0) ComposeInfo(i);
    }

    /// <summary>Self-test: the explanations now live in the ⓘ tooltips, nothing to unfold.</summary>
    internal void ExpandAll() { }

    /// <summary>Self-test: every ⓘ has its explanation filled in.</summary>
    internal bool AllInfoFilled() => _infoTexts.All(t => t.Text.Text.Length > 0);

    /// <summary>Self-test: shows the read-out of the loudness chart as if the mouse were over it.</summary>
    internal void HoverChartForTest() => _loudness.HoverAt(0.82);

    private UIElement BuildPeaksTile()
    {
        System.Windows.Automation.AutomationProperties.SetName(_ceiling, "Techo de picos");
        _ceiling.Height = 156;
        _ceiling.MaxWidth = 220;
        _ceiling.Width = 200;
        var onOff = Theme.Label("Protección", 14, Theme.Text, FontWeights.SemiBold);
        onOff.VerticalAlignment = VerticalAlignment.Center;
        onOff.Margin = new Thickness(10, 0, 0, 0);
        _peaks.VerticalAlignment = VerticalAlignment.Center;
        var toggle = Theme.Row(_peaks, onOff);
        toggle.VerticalAlignment = VerticalAlignment.Center;
        toggle.Margin = new Thickness(8, 8, 24, 8);
        var wrap = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        wrap.Children.Add(toggle);
        wrap.Children.Add(_ceiling);
        return Tile("Protección de picos", "Que ningún golpe fuerte te sobresalte. El arco es el techo de picos: hasta dónde pueden llegar los golpes fuertes.",
            wrap, Setting.PeakProtection, info2: Setting.Ceiling);
    }

    private UIElement BuildRecordTile()
    {
        _record.ToolTip = "Guarda cada 0,2 s lo que entra, lo que sale y los ajustes, para afinar los perfiles";
        _markLoud.ToolTip = "Marca este momento como demasiado alto (también Ctrl+Alt+Flecha arriba mientras grabas)";
        _markQuiet.ToolTip = "Marca este momento como demasiado bajo (también Ctrl+Alt+Flecha abajo mientras grabas)";
        _openLogs.ToolTip = "Abre la carpeta Documentos\\SoundComfort\\Registros";
        _record.Click += ToggleRecording;
        _markLoud.Click += () => { _model.MarkRecording("alto"); UpdateRecordRow(); };
        _markQuiet.Click += () => { _model.MarkRecording("bajo"); UpdateRecordRow(); };
        _openLogs.Click += () =>
        {
            System.IO.Directory.CreateDirectory(LogsFolder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{LogsFolder}\"") { UseShellExecute = true });
        };
        _model.RecordingChanged += () => Dispatcher.BeginInvoke(UpdateRecordRow);
        foreach (var b in new[] { _record, _markLoud, _markQuiet, _openLogs }) b.Margin = new Thickness(4, 0, 4, 8);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Children = { _record, _markLoud, _markQuiet, _openLogs } };
        _recordStatus.FontSize = 13;
        _recordStatus.Foreground = Theme.TextMuted;
        _recordStatus.TextAlignment = TextAlignment.Center;
        UpdateRecordRow();
        return Tile("Registro de volumen", "Para afinar los perfiles con lo que oyes.", Theme.Column(buttons, _recordStatus), infoText:
            "Graba mientras ves algo y pulsa «Muy alto» o «Muy bajo» cuando un momento te moleste (también Ctrl+Alt+↑ / Ctrl+Alt+↓, incluso en pantalla completa).\n" +
            "El registro se guarda en Documentos\\SoundComfort\\Registros; envíamelo para ajustar los perfiles.");
    }

    private void ToggleRecording()
    {
        if (_model.Recorder is not null)
        {
            var path = _model.Recorder.Path;
            _model.StopRecording();
            _recordStatus.Text = $"Guardado en {path}. Envíamelo para afinar los perfiles.";
            return;
        }
        try
        {
            _model.StartRecording(VolumeRecorder.Create(LogsFolder, DateTime.Now));
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            _recordStatus.Text = "No se pudo crear el registro: " + e.Message;
        }
    }

    private void UpdateRecordRow()
    {
        var rec = _model.Recorder;
        bool on = rec is not null;
        _record.Text = on ? "Detener registro" : "Grabar registro";
        _record.IsSelected = on;
        _markLoud.IsEnabled = on;
        _markQuiet.IsEnabled = on;
        if (on)
        {
            var t = rec!.Elapsed(DateTime.Now);
            _recordStatus.Text = $"Grabando {(int)t.TotalMinutes:00}:{t.Seconds:00} · {rec.Marks} marca{(rec.Marks == 1 ? "" : "s")}. " +
                                 "Marca con los botones o con Ctrl+Alt+↑ / Ctrl+Alt+↓ aunque estés en pantalla completa.";
        }
        else if (!_recordStatus.Text.StartsWith("Guardado") && !_recordStatus.Text.StartsWith("No se pudo"))
        {
            _recordStatus.Text = "Graba mientras ves una película y marca los momentos que suenen demasiado altos o bajos.";
        }
    }

    /// <summary>A live fact under the level: a small glass pill that lights up when it matters.</summary>
    private static (Border, TextBlock) Pill(string icon, string text)
    {
        var t = Theme.Label(text, 13, Theme.TextMuted, FontWeights.SemiBold);
        t.TextWrapping = TextWrapping.NoWrap;
        var i = Theme.Icon(icon, 12, Theme.TextMuted);
        i.Margin = new Thickness(0, 0, 6, 0);
        var b = new Border
        {
            Padding = new Thickness(10, 4, 12, 5),
            Margin = new Thickness(3, 0, 3, 6),
            CornerRadius = new CornerRadius(14),
            Background = Theme.Raised,
            BorderBrush = Theme.CardBorder,
            BorderThickness = new Thickness(1),
            Child = Theme.Row(i, t),
        };
        return (b, t);
    }

    private static void SetPill((Border Box, TextBlock Text) pill, string text, bool active, Brush? activeBrush = null, Brush? activeBack = null)
    {
        if (pill.Text.Text != text) pill.Text.Text = text;
        var fg = active ? activeBrush ?? Theme.AccentText : Theme.TextMuted;
        if (pill.Text.Foreground == fg) return;
        pill.Text.Foreground = fg;
        pill.Box.Background = active ? activeBack ?? Theme.AccentSoft : Theme.Raised;
        if (pill.Box.Child is StackPanel sp && sp.Children[0] is TextBlock icon) icon.Foreground = fg;
    }

    private static Border LegendLine(Brush b) => new()
    {
        Width = 14, Height = 3, Background = b, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 6, 0),
    };

    private static ActionButton RoundButton(string icon, string name)
    {
        var b = new ActionButton("", ButtonKind.Normal, icon)
        {
            Width = 44, Height = 44, Padding = new Thickness(0), CornerRadius = new CornerRadius(22), ToolTip = name,
        };
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        return b;
    }

    internal static ImageSource? LoadLogo()
    {
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("SoundComfort.App.Assets.SoundComfort.png");
            if (s is null) return null;
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = s;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch (Exception) { return null; }
    }

    // ---------------------------------------------------------------------------------------------
    // Behaviour

    private void WireEvents()
    {
        _power.Toggled += on => _model.SetEnabled(on);
        _level.ValueChanged += v => _model.SetComfortLevel((float)v);
        _intensity.ValueChanged += v => _model.SetIntensity((float)v);
        _compression.ValueChanged += v => _model.SetCompression((float)v);
        _dialog.ValueChanged += v => _model.SetDialog((float)v);
        _maxBoost.ValueChanged += v => _model.SetMaxBoost((float)v);
        _riseSpeed.ValueChanged += v => _model.SetRiseSpeed((float)v);
        _volume.ValueChanged += v => _model.SetVolumePercent((float)v);
        _ceiling.ValueChanged += v => _model.SetCeiling((float)v);
        _peaks.Toggled += on => _model.SetPeakProtection(on);
        _compare.PressedChanged += pressed => _model.CompareOriginal(pressed);
        _devicesButton.Click += ShowDevices;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _overlay.Visibility == Visibility.Visible && _model.Config.FirstRunCompleted) HideOverlay();
        };
    }

    /// <summary>Puts the model values into the controls (also after tray or shortcut changes).</summary>
    private void SyncControls()
    {
        if (_syncing) return;
        _syncing = true;
        var s = _model.Settings;
        _power.IsOn = s.Enabled;
        _level.Value = _model.ComfortLevel;
        if (_chipsKey != ChipsKey()) RebuildProfileChips();
        foreach (var (id, chip) in _chips) chip.IsSelected = id == s.Profile && s.PresetName is null;
        _profileDescription.Text = (s.PresetName is { } preset ? $"Tu perfil «{preset}»" : Profiles.Info(s.Profile).Description) + ". " + ProfileSummary(s);
        _intensity.Value = s.Intensity;
        _compression.Value = s.Compression;
        _dialog.Value = s.Dialog;
        _maxBoost.Value = s.MaxBoostDb;
        _riseSpeed.Value = s.RiseSpeed;
        _volume.Value = Math.Round(_model.VolumePercent);
        _ceiling.Value = s.CeilingDb;
        _peaks.IsOn = s.PeakProtection;
        _ceiling.IsEnabled = s.PeakProtection;
        _intensityValue.Text = Scales.Percent(s.Intensity);
        _compressionValue.Text = Scales.CompressionWord(s.Compression);
        _dialogValue.Text = Scales.Percent(s.Dialog);
        _maxBoostValue.Text = $"+{s.MaxBoostDb:0}\u00A0dB";
        _riseSpeedValue.Text = Scales.Percent(s.RiseSpeed);
        _volumeValue.Text = $"{Math.Round(_model.VolumePercent)}\u00A0%";
        _ceilingValue.Text = $"{s.CeilingDb:0.0}\u00A0dB".Replace("-", "−");
        SetHelp(Setting.Comfort, s.CapMode
            ? $"Si lo subes: permites sonidos más fuertes.\nSi lo bajas: nada sonará más fuerte que este nivel, aunque haya explosiones.\nAhora: techo en el nivel {_model.ComfortLevel:0.#}."
            : SettingHelp.Full(Setting.Comfort, _model.ComfortLevel));
        SetHelp(Setting.Intensity, s.CapMode
            ? $"Si lo subes: los diálogos y pasajes bajos se oyen mejor (nunca por encima del techo).\nSi lo bajas: lo bajo se queda como en el original.\nAhora: lo bajo sube como mucho {Math.Min(15 * s.Intensity, s.MaxBoostDb):0}\u00A0dB."
            : SettingHelp.Full(Setting.Intensity, s.Intensity));
        SetHelp(Setting.Compression, SettingHelp.Full(Setting.Compression, s.Compression));
        SetHelp(Setting.Dialog, SettingHelp.Full(Setting.Dialog, s.Dialog));
        SetHelp(Setting.MaxBoost, SettingHelp.Full(Setting.MaxBoost, s.MaxBoostDb));
        SetHelp(Setting.RiseSpeed, SettingHelp.Full(Setting.RiseSpeed, s.RiseSpeed));
        SetHelp(Setting.Volume, SettingHelp.Full(Setting.Volume, _model.VolumePercent));
        SetHelp(Setting.PeakProtection, SettingHelp.Full(Setting.PeakProtection, s.PeakProtection ? 1 : 0));
        SetHelp(Setting.Ceiling, s.PeakProtection ? SettingHelp.Full(Setting.Ceiling, s.CeilingDb) : "Ahora: solo funciona con la protección de picos activada.");
        _syncing = false;
    }

    /// <summary>What a profile actually sets, so the user sees what choosing it changes.</summary>
    private static string ProfileSummary(AudioSettings s) => s.CapMode
        ? $"Techo en nivel {Scales.LufsToComfort(s.TargetLufs):0.#}: lo que lo supere se baja al momento; " +
          $"lo más bajo sube como mucho {Math.Min(15 * s.Intensity, s.MaxBoostDb):0} dB (intensidad y subida máxima). Si mueves un ajuste pasa a Personalizado, con el techo activo."
        : $"Fija nivel {Scales.LufsToComfort(s.TargetLufs):0.#}, intensidad {Scales.Percent(s.Intensity)}, " +
        $"compresión {Scales.CompressionWord(s.Compression).ToLowerInvariant()}, diálogos {Scales.Percent(s.Dialog)}, " +
        $"subida máxima +{s.MaxBoostDb:0} dB y rapidez {Scales.Percent(s.RiseSpeed)}. " +
        "Si mueves un ajuste pasa a Personalizado.";

    private void Tick()
    {
        _model.Flush();
        if (DateTime.UtcNow >= _nextDeviceCheck) RefreshDevices();
        if (IsVisible && WindowState != WindowState.Minimized)
        {
            RefreshMeters();
            if (_model.Recorder is not null && DateTime.UtcNow.Millisecond < 100) UpdateRecordRow();
        }
        else _lastState = _model.Refresh().State;  // keep the history going while hidden
    }

    private void RefreshMeters()
    {
        var snap = _model.Refresh();
        _lastState = snap.State;
        var m = snap.Meters;
        var s = _model.Settings;
        bool live = snap.State == EffectState.Active;
        bool hasSound = live && m.InputShortTermLufs > -60f;

        _headline.Text = snap.Status.Headline;
        _detail.Text = snap.Status.Detail;
        _level.Marker = hasSound && !_model.ComparingOriginal ? Scales.LufsToComfort(m.OutputShortTermLufs) : null;
        _level.InvalidateVisual();

        SetPill(_voicePill, snap.VoiceDetected ? "Voz detectada" : "Sin voz", snap.VoiceDetected);
        float gain = snap.TotalGainDb;
        SetPill(_gainPill, hasSound && s.Enabled ? $"{Scales.SignedDb(gain)} aplicados" : "Sin ajuste", hasSound && Math.Abs(gain) >= 1, gain < 0 ? Theme.Text : Theme.AccentText, gain < 0 ? Theme.RaisedHover : null);
        float peak = m.LimiterGainDb + m.CompressorGainDb;
        bool containing = hasSound && s.Enabled && peak < -2f;
        SetPill(_peakPill, containing ? $"Conteniendo {Scales.SignedDb(peak)}" : "Picos bajo control", containing, Theme.Warning, Theme.WarningSoft);

        RefreshCharts();
        _compare.IsSelected = _model.ComparingOriginal;
    }

    private static string Lufs(float v) => $"{v:0.0}\u00A0LUFS".Replace("-", "−");

    private void RefreshDevices()
    {
        _nextDeviceCheck = DateTime.UtcNow.AddSeconds(5);
        try { _endpoints = _registrar.Endpoints(); }
        catch (Exception e) { Log.Write("Endpoints: " + e.Message); _endpoints = Array.Empty<AudioEndpoint>(); }

        var installed = _endpoints.Where(e => e.Status == EndpointStatus.Installed).ToList();
        var broken = _endpoints.Where(e => e.Status == EndpointStatus.NeedsRepair).ToList();
        var def = _endpoints.FirstOrDefault(e => e.IsDefault);
        var state = _lastState;

        if (installed.Count == 0)
        {
            _stateDot.Fill = Theme.Warning;
            _stateText.Text = "Sin activar";
            _stateText.ToolTip = "Sin activar en ningún dispositivo";
        }
        else
        {
            var target = installed.FirstOrDefault(e => e.IsDefault) ?? installed[0];
            _stateDot.Fill = state == EffectState.Active ? Theme.Accent : Theme.TextFaint;
            var full = (state == EffectState.Active ? "Activo en " : "Instalado en ") + target.Name +
                       (installed.Count > 1 ? $" y {installed.Count - 1} más" : "");
            // Short text in the bar (never cut); the device name is in the tooltip and in «Dispositivos».
            _stateText.Text = state == EffectState.Active ? "Activo" : "Instalado";
            _stateText.ToolTip = full;
        }

        if (broken.Count > 0)
            ShowBanner($"Una actualización de Windows o del controlador ha desactivado SoundComfort en {broken[0].Name}.",
                       "Reparar", () => RunDeviceCommand("repair"));
        else if (installed.Count == 0 && _endpoints.Count > 0)
            ShowBanner("SoundComfort todavía no está activo en tus altavoces o auriculares.",
                       def is null ? "Elegir dispositivo" : $"Activar en {def.Name}",
                       () => { if (def is null) ShowDevices(); else RunDeviceCommand("install", def.Id); });
        else if (installed.Count > 0 && def is not null && def.Status != EndpointStatus.Installed && def.Active)
            ShowBanner($"Tu salida de audio actual ({def.Name}) no tiene SoundComfort.", "Activar aquí",
                       () => RunDeviceCommand("install", def.Id));
        else
            _banner.Visibility = Visibility.Collapsed;
    }

    private string? _bannerKey;

    private void ShowBanner(string text, string action, Action onClick)
    {
        if (_bannerKey == text + action && _banner.Visibility == Visibility.Visible) return;
        _bannerKey = text + action;
        var msg = Theme.Label(text, 13, Theme.Text);
        msg.VerticalAlignment = VerticalAlignment.Center;
        var icon = Theme.Icon(Theme.IconWarning, 16, Theme.Warning);
        icon.Margin = new Thickness(0, 0, 12, 0);
        var button = new ActionButton(action, ButtonKind.Primary);
        button.Click += onClick;
        var dock = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(button, Dock.Right);
        dock.Children.Add(icon);
        dock.Children.Add(button);
        dock.Children.Add(msg.With(m => m.Margin = new Thickness(0, 0, 12, 0)));
        _banner.Child = dock;
        _banner.Background = Theme.WarningSoft;
        _banner.BorderBrush = Theme.Warning;
        _banner.BorderThickness = new Thickness(1);
        _banner.CornerRadius = new CornerRadius(12);
        _banner.Padding = new Thickness(16, 10, 10, 10);
        _banner.Visibility = Visibility.Visible;
    }

    // ---------------------------------------------------------------------------------------------
    // Devices and options

    private TextBlock? _busyText;

    private async void RunDeviceCommand(params string[] args)
    {
        if (_busyText is not null)
        {
            _busyText.Text = "Aplicando cambios… el sonido se cortará un segundo.";
            _busyText.Foreground = Theme.TextMuted;
        }
        IsEnabled = false;
        var result = await _runElevated(args);
        IsEnabled = true;
        _nextDeviceCheck = DateTime.MinValue;
        RefreshDevices();
        if (_overlay.Visibility == Visibility.Visible && _overlayContent.Tag as string == "devices") ShowDevices();
        if (_busyText is not null)
        {
            _busyText.Text = result.Message;
            _busyText.Foreground = result.Ok ? Theme.Accent : Theme.Danger;
        }
        else if (!result.Ok)
        {
            ShowBanner(result.Message, "Ver dispositivos", ShowDevices);
        }
    }

    private void ShowDevices()
    {
        var list = new StackPanel();
        if (_endpoints.Count == 0)
            list.Children.Add(Theme.Label("No se han encontrado salidas de audio.", 13, Theme.TextMuted));
        foreach (var e in _endpoints.Where(e => e.Active || e.Status != EndpointStatus.NotInstalled))
            list.Children.Add(DeviceRow(e));

        var hidden = _endpoints.Count(e => !e.Active && e.Status == EndpointStatus.NotInstalled);
        if (hidden > 0)
            list.Children.Add(Theme.Label($"{hidden} dispositivo(s) desconectado(s) no se muestran.", 12, Theme.TextFaint)
                .With(t => t.Margin = new Thickness(0, 4, 0, 0)));

        _busyText = Theme.Label("Activar o quitar pide permiso de administrador una vez y reinicia el audio un segundo.", 12, Theme.TextFaint);
        _busyText.Margin = new Thickness(0, 12, 0, 0);

        var startup = new ToggleSwitch("Iniciar con Windows", 40, 22) { IsOn = _model.Config.StartWithWindows };
        startup.Toggled += on => { _model.SetOptions(on, _model.Config.StartMinimized); Autostart.Apply(on); };
        var minimized = new ToggleSwitch("Abrir en la bandeja", 40, 22) { IsOn = _model.Config.StartMinimized };
        minimized.Toggled += on => _model.SetOptions(_model.Config.StartWithWindows, on);

        var close = new ActionButton("Listo", ButtonKind.Primary) { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        close.Click += HideOverlay;

        var body = Theme.Column(
            Theme.Label("Dispositivos y opciones", 20, Theme.Text, FontWeights.SemiBold),
            Theme.Label("SoundComfort funciona en todo el sonido del dispositivo donde lo actives, aunque cierres esta ventana.", 12, Theme.TextMuted)
                .With(t => t.Margin = new Thickness(0, 4, 0, 16)),
            Theme.Heading("Salidas de audio"),
            list,
            _busyText,
            Theme.Heading("Opciones").With(h => h.Margin = new Thickness(0, 20, 0, 10)),
            OptionRow(startup, "Iniciar con Windows", "Para que tus ajustes se apliquen siempre"),
            OptionRow(minimized, "Abrir en la bandeja", "Arranca sin mostrar la ventana"),
            Theme.Label($"Atajo global: {_model.Config.Hotkey} activa o desactiva el procesado.", 12, Theme.TextMuted)
                .With(t => t.Margin = new Thickness(0, 10, 0, 0)),
            close);
        ShowOverlay(Theme.CardBox(body, new Thickness(26)).With(b => { b.MaxWidth = 620; b.Margin = new Thickness(16); }), "devices");
    }

    private UIElement DeviceRow(AudioEndpoint e)
    {
        var icon = Theme.Icon(e.Name.Contains("uricular", StringComparison.OrdinalIgnoreCase) ? Theme.IconHeadphones : Theme.IconSpeaker, 18, Theme.TextMuted);
        icon.Margin = new Thickness(0, 0, 14, 0);
        string status = !e.Active ? "Desconectado"
            : e.Status switch
            {
                EndpointStatus.Installed => e.Slot == EffectRegistrar.LfxSlot || e.Slot == EffectRegistrar.SfxSlot ? "Activo · modo alternativo" : "Activo",
                EndpointStatus.NeedsRepair => "Necesita reparación",
                _ => "Sin SoundComfort",
            };
        var statusBrush = e.Status == EndpointStatus.Installed ? Theme.Accent : e.Status == EndpointStatus.NeedsRepair ? Theme.Warning : Theme.TextFaint;
        var texts = Theme.Column(
            Theme.Label(e.DisplayName, 13, Theme.Text, FontWeights.SemiBold),
            Theme.Row(Theme.Label(status, 12, statusBrush),
                      Theme.Label(e.IsDefault ? "  ·  salida predeterminada" : "", 12, Theme.TextFaint)));
        texts.VerticalAlignment = VerticalAlignment.Center;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (e.Status == EndpointStatus.Installed)
        {
            bool alt = e.Slot == EffectRegistrar.LfxSlot || e.Slot == EffectRegistrar.SfxSlot;
            var mode = new ActionButton(alt ? "Modo normal" : "Modo alternativo", ButtonKind.Ghost)
            {
                ToolTip = alt ? "Volver a la posición recomendada" : "Si no notas ningún efecto, prueba esta otra posición",
                Margin = new Thickness(0, 0, 8, 0),
            };
            mode.Click += () => RunDeviceCommand("install", e.Id, alt ? "auto" : "alternativo");
            var remove = new ActionButton("Quitar", ButtonKind.Normal);
            remove.Click += () => RunDeviceCommand("uninstall", e.Id);
            buttons.Children.Add(mode);
            buttons.Children.Add(remove);
        }
        else if (e.Status == EndpointStatus.NeedsRepair)
        {
            var repair = new ActionButton("Reparar", ButtonKind.Primary, Theme.IconRefresh);
            repair.Click += () => RunDeviceCommand("repair");
            buttons.Children.Add(repair);
        }
        else if (e.Active)
        {
            var add = new ActionButton("Activar", ButtonKind.Primary);
            add.Click += () => RunDeviceCommand("install", e.Id);
            buttons.Children.Add(add);
        }

        var dock = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(buttons, Dock.Right);
        dock.Children.Add(icon);
        dock.Children.Add(buttons);
        dock.Children.Add(texts);
        return new Border
        {
            Background = Theme.Raised,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 12, 12, 12),
            Margin = new Thickness(0, 0, 0, 8),
            Child = dock,
        };
    }

    private static UIElement OptionRow(ToggleSwitch toggle, string title, string hint)
    {
        toggle.VerticalAlignment = VerticalAlignment.Center;
        var t = Theme.Column(Theme.Label(title, 13, Theme.Text, FontWeights.SemiBold), Theme.Label(hint, 12, Theme.TextMuted));
        t.Margin = new Thickness(12, 0, 0, 0);
        var row = Theme.Row(toggle, t);
        row.Margin = new Thickness(0, 0, 0, 10);
        return row;
    }

    private void ShowWelcome()
    {
        var chips = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var p in Profiles.All.Where(p => p.Id != ProfileId.Custom))
        {
            var chip = new ActionButton(p.Name, ButtonKind.Chip) { Margin = new Thickness(0, 0, 8, 8), IsSelected = p.Id == _model.Settings.Profile, ToolTip = p.Description };
            chip.Click += () =>
            {
                _model.SelectProfile(p.Id);
                foreach (ActionButton c in chips.Children) c.IsSelected = c == chip;
            };
            chips.Children.Add(chip);
        }

        var def = _endpoints.FirstOrDefault(e => e.IsDefault) ?? _endpoints.FirstOrDefault(e => e.Active);
        bool needsInstall = _endpoints.All(e => e.Status != EndpointStatus.Installed) && def is not null;
        var start = new ActionButton(needsInstall ? $"Activar en {def!.Name} y empezar" : "Empezar", ButtonKind.Primary)
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 22, 0, 0),
        };
        start.Click += () =>
        {
            _model.CompleteFirstRun();
            HideOverlay();
            if (needsInstall) RunDeviceCommand("install", def!.Id);
        };

        var body = Theme.Column(
            Theme.Label("Bienvenido a SoundComfort", 24, Theme.Text, FontWeights.SemiBold),
            Theme.Label("Diálogos claros y explosiones contenidas, sin tocar el mando a cada escena.", 13, Theme.TextMuted)
                .With(t => t.Margin = new Thickness(0, 6, 0, 18)),
            Bullet("Elige tu nivel de confort del 1 al 10: el volumen se mantendrá cerca de ese punto."),
            Bullet("Funciona con todo lo que suena en tu PC: Netflix, YouTube, juegos, reproductores…"),
            Bullet("Puedes cerrar la ventana: sigue funcionando desde la bandeja del sistema."),
            Theme.Heading("¿Qué sueles escuchar?").With(h => h.Margin = new Thickness(0, 18, 0, 6)),
            chips,
            start);
        ShowOverlay(Theme.CardBox(body, new Thickness(28)).With(b => { b.MaxWidth = 560; b.Margin = new Thickness(16); }), "welcome");
    }

    private static UIElement Bullet(string text)
    {
        var dot = Theme.Icon(Theme.IconCheck, 12, Theme.Accent);
        dot.Margin = new Thickness(0, 2, 10, 0);
        dot.VerticalAlignment = VerticalAlignment.Top;
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(dot, Dock.Left);
        row.Children.Add(dot);
        row.Children.Add(Theme.Label(text, 13, Theme.Text));
        return row;
    }

    private void ShowOverlay(UIElement card, string tag)
    {
        _overlayContent.Content = card;
        _overlayContent.Tag = tag;
        _overlay.Visibility = Visibility.Visible;
        Animate(_overlay, UIElement.OpacityProperty, 0, 1, 180);
        if (card is FrameworkElement fe && SystemParameters.ClientAreaAnimation)
        {
            var scale = new ScaleTransform(1, 1);
            fe.RenderTransformOrigin = new Point(0.5, 0.5);
            fe.RenderTransform = scale;
            Animate(fe, UIElement.OpacityProperty, 0, 1, 220);
            foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
            {
                var grow = new DoubleAnimation(0.96, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
                grow.Freeze();
                scale.BeginAnimation(p, grow);
            }
        }
    }

    private void HideOverlay()
    {
        _overlay.Visibility = Visibility.Collapsed;
        _overlayContent.Content = null;
        _overlayContent.Tag = null;
        _busyText = null;
    }

    public void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        RefreshMeters();
    }

    public void StopTimer() => _timer.Stop();
}

/// <summary>Thin scroll position bar that only appears when the window is shorter than its content.</summary>
internal sealed class ScrollIndicator : FrameworkElement
{
    private double _offset, _viewport, _extent;

    public ScrollIndicator() { Width = 4; IsHitTestVisible = false; }

    public void Update(ScrollViewer sv)
    {
        _offset = sv.VerticalOffset;
        _viewport = sv.ViewportHeight;
        _extent = sv.ExtentHeight;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_extent <= _viewport + 1 || _extent <= 0) return;
        double h = ActualHeight;
        double thumb = Math.Max(30, h * _viewport / _extent);
        double y = (h - thumb) * _offset / Math.Max(1, _extent - _viewport);
        dc.DrawRoundedRectangle(Theme.TextFaint, null, new Rect(0, y, ActualWidth, thumb), 2, 2);
    }
}
