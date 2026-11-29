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
    private readonly TextBlock _stateText = Theme.Label("", 12, Theme.TextMuted);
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
    private readonly TextBlock _recordStatus = Theme.Label("", 11, Theme.TextMuted);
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
        MinWidth = 480;
        MinHeight = 420;
        ResizeMode = ResizeMode.CanResize;
        SizeChanged += (_, e) => { ApplyLayout(e.NewSize.Width); _scrollIndicator.InvalidateVisual(); };
        StateChanged += (_, _) =>
        {
            // A maximized borderless window extends past the screen edge by the resize border.
            if (Content is FrameworkElement root) root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            if (_maximize is not null) _maximize.ToolTip = WindowState == WindowState.Maximized ? "Restaurar" : "Maximizar";
        };
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Theme.Background;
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
    }

    // ---------------------------------------------------------------------------------------------
    // Layout

    private UIElement Build()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var titleBar = BuildTitleBar();
        root.Children.Add(titleBar);

        // Dashboard of tiles (4 / 2 / 1 columns depending on the width), dark and flat:
        // the level gauge and the live charts first, then profiles, then one gauge per setting.
        ConfigureGauges();
        _tiles.Add(BuildLevelTile(), 1, 2);
        _tiles.Add(BuildLoudnessTile(), 3, 2);
        _tiles.Add(BuildGainTile(), 2, 1);
        _tiles.Add(BuildVoiceTile(), 2, 1);
        _tiles.Add(BuildProfilesTile(), 2, 2);
        _tiles.Add(GaugeTile("Intensidad", _intensity, Setting.Intensity), 1, 1);
        _tiles.Add(GaugeTile("Prioridad de diálogos", _dialog, Setting.Dialog), 1, 1);
        _tiles.Add(GaugeTile("Subida máxima", _maxBoost, Setting.MaxBoost), 1, 1);
        _tiles.Add(GaugeTile("Rapidez de subida", _riseSpeed, Setting.RiseSpeed), 1, 1);
        _tiles.Add(GaugeTile("Compresión", _compression, Setting.Compression), 1, 1);
        _tiles.Add(GaugeTile("Volumen de salida", _volume, Setting.Volume), 1, 1);
        _tiles.Add(BuildPeaksTile(), 2, 2);
        _tiles.Add(BuildRecordTile(), 4, 2);

        _banner.Margin = new Thickness(0, 0, 0, 14);
        var content = new StackPanel { Margin = new Thickness(20, 4, 20, 24), Children = { _banner, _tiles } };
        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Content = content,
        };
        scroller.ScrollChanged += (_, _) => _scrollIndicator.Update(scroller);
        Grid.SetRow(scroller, 1);
        _scrollIndicator.HorizontalAlignment = HorizontalAlignment.Right;
        _scrollIndicator.Margin = new Thickness(0, 4, 4, 8);
        Grid.SetRow(_scrollIndicator, 1);
        root.Children.Add(scroller);
        root.Children.Add(_scrollIndicator);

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

    private readonly TileGrid _tiles = new();
    private ActionButton? _maximize;

    /// <summary>4 columns on wide windows, 2 on medium ones and 1 on narrow ones.</summary>
    private void ApplyLayout(double width)
    {
        if (double.IsNaN(width)) return;
        _tiles.Columns = width >= 1120 ? 4 : width >= 700 ? 2 : 1;
    }

    /// <summary>A flat dark tile with a title and an optional element on the right of it.</summary>
    private static Border Tile(string title, UIElement body, UIElement? headerRight = null)
    {
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        if (headerRight is not null)
        {
            DockPanel.SetDock(headerRight, Dock.Right);
            head.Children.Add(headerRight);
        }
        var label = Theme.Label(title, 15, Theme.Text, FontWeights.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(label);
        DockPanel.SetDock(head, Dock.Top);
        return new Border
        {
            Background = Theme.Card,
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(20, 18, 20, 18),
            Child = new DockPanel { Children = { head, body } },
        };
    }

    private UIElement BuildTitleBar()
    {
        var bar = new DockPanel { Margin = new Thickness(22, 0, 8, 0), LastChildFill = true };
        var name = Theme.Label("SoundComfort", 14, Theme.Text, FontWeights.SemiBold);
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
        _stateText.TextTrimming = TextTrimming.CharacterEllipsis;
        _stateText.VerticalAlignment = VerticalAlignment.Center;
        _stateDot.VerticalAlignment = VerticalAlignment.Center;
        var state = Theme.Row(_stateDot, _stateText);
        state.HorizontalAlignment = HorizontalAlignment.Right;
        state.VerticalAlignment = VerticalAlignment.Center;
        state.Margin = new Thickness(0, 0, 16, 0);
        bar.Children.Add(state);
        return bar;
    }

    private static readonly System.Globalization.CultureInfo Es = System.Globalization.CultureInfo.GetCultureInfo("es-ES");

    private void ConfigureGauges()
    {
        _level.Format = v => v.ToString("0.#", Es);
        _level.MinLabel = "1";
        _level.MaxLabel = "10";
        _level.ValueScale = 0.5;
        _level.ToolTip = "Arrastra por el arco, usa la rueda o las flechas para elegir tu nivel. La raya blanca marca cómo suena ahora.";
        _intensity.Format = v => $"{v * 100:0} %";
        _intensity.MinLabel = "Natural"; _intensity.MaxLabel = "Estable";
        _dialog.Format = v => $"{v * 100:0} %";
        _dialog.MinLabel = "Original"; _dialog.MaxLabel = "Voz clara";
        _maxBoost.Format = v => $"+{v:0} dB";
        _maxBoost.MinLabel = "0"; _maxBoost.MaxLabel = "+32";
        _riseSpeed.Format = v => $"{v * 100:0} %";
        _riseSpeed.MinLabel = "Lenta"; _riseSpeed.MaxLabel = "Rápida";
        _compression.Format = v => Scales.CompressionWord((float)v);
        _compression.ValueScale = 0.3;
        _compression.MinLabel = "Natural"; _compression.MaxLabel = "Intensa";
        _volume.Format = v => $"{v:0} %";
        _volume.MinLabel = "0"; _volume.MaxLabel = "100";
        _ceiling.Format = v => $"{v:0.0} dB".Replace("-", "−");
        _ceiling.MinLabel = "−6"; _ceiling.MaxLabel = "−1";
        _ceiling.ValueScale = 0.34;
    }

    /// <summary>The comfort level as a half-circle gauge, − / +, the on/off switch and what happens now.</summary>
    private UIElement BuildLevelTile()
    {
        System.Windows.Automation.AutomationProperties.SetName(_level, "Nivel de confort");
        _level.Height = 190;
        var minus = RoundButton(Theme.IconMinus, "Bajar nivel");
        minus.Click += () => _model.SetComfortLevel(_model.ComfortLevel - 0.5f);
        var plus = RoundButton(Theme.IconAdd, "Subir nivel");
        plus.Click += () => _model.SetComfortLevel(_model.ComfortLevel + 0.5f);
        var caption = Theme.Label("Nivel de confort", 13, Theme.TextMuted, FontWeights.SemiBold);
        caption.VerticalAlignment = VerticalAlignment.Center;
        caption.Margin = new Thickness(14, 0, 14, 0);
        var steps = Theme.Row(minus, caption, plus);
        steps.HorizontalAlignment = HorizontalAlignment.Center;
        steps.Margin = new Thickness(0, 6, 0, 14);

        _power.ToolTip = $"Activar o desactivar ({_model.Config.Hotkey})";
        _power.VerticalAlignment = VerticalAlignment.Center;
        _headline.FontSize = 15;
        var live = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var p in new[] { _gainPill.Box, _voicePill.Box, _peakPill.Box }) live.Children.Add(p);
        _detail.Margin = new Thickness(0, 2, 0, 0);
        var help = HelpBlock(Setting.Comfort, out var toggle);
        help.Margin = new Thickness(0, 10, 0, 0);
        toggle.HorizontalAlignment = HorizontalAlignment.Left;
        return Tile("Nivel", Theme.Column(_level, steps, _headline, live, _detail, help, toggle), _power);
    }

    private HistoryRange _range = HistoryRange.Seconds30;
    private readonly Dictionary<HistoryRange, ActionButton> _rangeChips = new();

    private UIElement RangePills()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (r, label) in new[] { (HistoryRange.Seconds30, "30 s"), (HistoryRange.Minutes5, "5 min"), (HistoryRange.Minutes30, "30 min") })
        {
            var chip = new ActionButton(label, ButtonKind.Chip) { Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(6, 0, 0, 0), IsSelected = r == _range };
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
        _loudness.MinHeight = 210;
        _loudness.Height = double.NaN;
        _loudness.ReferenceLabel = "tu nivel";
        _compare.ToolTip = "Mientras lo mantienes oyes el sonido sin procesar, al mismo volumen, para notar la diferencia";
        _compare.Padding = new Thickness(14, 7, 16, 7);
        var hint = Theme.Label("Pasa el ratón por la gráfica para ver cada momento.", 12, Theme.TextFaint);
        hint.VerticalAlignment = VerticalAlignment.Center;
        var foot = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(_compare, Dock.Right);
        foot.Children.Add(_compare);
        foot.Children.Add(hint);
        var body = new DockPanel();
        DockPanel.SetDock(foot, Dock.Bottom);
        body.Children.Add(foot);
        body.Children.Add(_loudness);
        return Tile("Sonoridad: original y con SoundComfort", body, RangePills());
    }

    private UIElement BuildGainTile()
    {
        _gainChart.MinHeight = 150;
        var hint = Theme.Label("Verde: sube lo flojo. Blanco: baja lo fuerte.", 12, Theme.TextFaint).With(t => t.Margin = new Thickness(0, 10, 0, 0));
        var body = new DockPanel();
        DockPanel.SetDock(hint, Dock.Bottom);
        body.Children.Add(hint);
        body.Children.Add(_gainChart);
        return Tile("Ajuste aplicado", body);
    }

    private UIElement BuildVoiceTile()
    {
        _voiceChart.MinHeight = 150;
        _voiceChart.Reference = 60;
        _voiceChart.ReferenceLabel = "cuenta como diálogo";
        var hint = Theme.Label("Si casi nunca pasa de la línea, sube «Rapidez de subida» para que reconozca antes las voces.", 12, Theme.TextFaint)
            .With(t => t.Margin = new Thickness(0, 10, 0, 0));
        var body = new DockPanel();
        DockPanel.SetDock(hint, Dock.Bottom);
        body.Children.Add(hint);
        body.Children.Add(_voiceChart);
        return Tile("Voz detectada", body);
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
        _profileDescription.Margin = new Thickness(0, 4, 0, 14);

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

        var placeholder = Theme.Label("Guarda tus ajustes actuales con un nombre…", 14, Theme.TextFaint);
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
        _presetHint.Margin = new Thickness(4, 8, 0, 0);
        RebuildProfileChips();
        return Tile("Perfiles", Theme.Column(_profileChips, _profileDescription, saveRow, _presetHint));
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
                Margin = new Thickness(0, 0, 8, 8), ToolTip = p.Description, IsSelected = p.Id == s.Profile && s.PresetName is null,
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
                IsSelected = name == s.PresetName, ToolTip = "Tu perfil guardado", Margin = new Thickness(0, 0, 2, 8),
            };
            chip.Click += () => _model.ApplyPreset(name);
            var del = new ActionButton("", ButtonKind.Ghost, Theme.IconClose)
            {
                Width = 28, Height = 28, Padding = new Thickness(0), Margin = new Thickness(0, 0, 8, 8), ToolTip = $"Borrar «{name}»",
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

    /// <summary>A tile with one half-circle gauge, where it is now, and the details on demand.</summary>
    private UIElement GaugeTile(string title, ArcSlider gauge, Setting setting)
    {
        System.Windows.Automation.AutomationProperties.SetName(gauge, title);
        gauge.Margin = new Thickness(0, 0, 0, 10);
        var help = HelpBlock(setting, out var toggle);
        toggle.HorizontalAlignment = HorizontalAlignment.Left;
        var body = Theme.Column(gauge, help, toggle);
        return Tile(title, body);
    }

    private readonly Dictionary<Setting, (TextBlock Now, TextBlock More, TextBlock Toggle)> _helpBlocks = new();

    /// <summary>"Ahora: …" always visible; "Si lo subes / Si lo bajas" behind a "Qué consigo" link.</summary>
    private StackPanel HelpBlock(Setting s, out TextBlock toggle)
    {
        var now = Theme.Label("", 13, Theme.TextMuted);
        var more = Theme.Label("", 12, Theme.TextMuted).With(t => { t.LineHeight = 18; t.Margin = new Thickness(0, 6, 0, 0); t.Visibility = Visibility.Collapsed; });
        var link = Theme.Label("Qué consigo moviéndolo  ", 12, Theme.TextFaint, FontWeights.SemiBold);
        link.Cursor = Cursors.Hand;
        link.Margin = new Thickness(0, 8, 0, 0);
        link.MouseLeftButtonUp += (_, _) => ToggleHelp(s);
        _helpBlocks[s] = (now, more, link);
        toggle = link;
        return Theme.Column(now, more);
    }

    private void ToggleHelp(Setting s)
    {
        if (!_helpBlocks.TryGetValue(s, out var b)) return;
        bool open = b.More.Visibility != Visibility.Visible;
        b.More.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        b.Toggle.Text = open ? "Ocultar  " : "Qué consigo moviéndolo  ";
    }

    private void SetHelp(Setting s, string full)
    {
        if (!_helpBlocks.TryGetValue(s, out var b)) return;
        var lines = full.Split('\n');
        var nowLine = lines.LastOrDefault(l => l.StartsWith("Ahora")) ?? "";
        b.Now.Text = nowLine;
        b.More.Text = string.Join("\n", lines.Where(l => l != nowLine));
    }

    /// <summary>Self-test: unfolds every explanation, for a full screenshot.</summary>
    internal void ExpandAll()
    {
        foreach (var s in _helpBlocks.Keys.ToList())
            if (_helpBlocks[s].More.Visibility != Visibility.Visible) ToggleHelp(s);
    }

    /// <summary>Self-test: shows the read-out of the loudness chart as if the mouse were over it.</summary>
    internal void HoverChartForTest() => _loudness.HoverAt(0.82);

    private UIElement BuildPeaksTile()
    {
        System.Windows.Automation.AutomationProperties.SetName(_ceiling, "Techo de picos");
        _ceiling.ToolTip = "Hasta dónde pueden llegar los golpes fuertes";
        var peaksHelp = HelpBlock(Setting.PeakProtection, out var t1);
        t1.HorizontalAlignment = HorizontalAlignment.Left;
        var left = Theme.Column(peaksHelp, t1);
        left.Margin = new Thickness(0, 0, 12, 0);
        _ceiling.Margin = new Thickness(0, 0, 0, 8);
        var ceilingHelp = HelpBlock(Setting.Ceiling, out var t2);
        t2.HorizontalAlignment = HorizontalAlignment.Left;
        var right = Theme.Column(Theme.Label("Techo de picos", 13, Theme.TextMuted, FontWeights.SemiBold).With(t => t.Margin = new Thickness(0, 0, 0, 6)),
                                 _ceiling, ceilingHelp, t2);
        right.Margin = new Thickness(12, 0, 0, 0);
        var grid = new UniformGrid { Columns = 2 };
        grid.Children.Add(left);
        grid.Children.Add(right);
        _peaks.VerticalAlignment = VerticalAlignment.Center;
        return Tile("Protección de picos", grid, _peaks);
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
        foreach (var b in new[] { _record, _markLoud, _markQuiet, _openLogs }) b.Margin = new Thickness(0, 0, 8, 8);
        var buttons = new WrapPanel { Children = { _record, _markLoud, _markQuiet, _openLogs } };
        _recordStatus.FontSize = 13;
        UpdateRecordRow();
        return Tile("Registro de volumen", Theme.Column(buttons, _recordStatus));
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

    /// <summary>A live fact in the hero line: plain text with a small icon, coloured when it matters.</summary>
    private static (Border, TextBlock) Pill(string icon, string text)
    {
        var t = Theme.Label(text, 14, Theme.TextMuted, FontWeights.SemiBold);
        t.TextWrapping = TextWrapping.NoWrap;
        var i = Theme.Icon(icon, 13, Theme.TextMuted);
        i.Margin = new Thickness(0, 0, 6, 0);
        var b = new Border { Padding = new Thickness(0, 4, 0, 4), Margin = new Thickness(0, 0, 18, 0), Child = Theme.Row(i, t) };
        return (b, t);
    }

    private static void SetPill((Border Box, TextBlock Text) pill, string text, bool active, Brush? activeBrush = null, Brush? activeBack = null)
    {
        pill.Text.Text = text;
        var fg = active ? activeBrush ?? Theme.Accent : Theme.TextMuted;
        pill.Text.Foreground = fg;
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
        SetPill(_gainPill, hasSound && s.Enabled ? $"{Scales.SignedDb(gain)} aplicados" : "Sin ajuste", hasSound && Math.Abs(gain) >= 1, gain < 0 ? Theme.Text : Theme.Accent);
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
            _stateText.Text = "Sin activar en ningún dispositivo";
        }
        else
        {
            var target = installed.FirstOrDefault(e => e.IsDefault) ?? installed[0];
            _stateDot.Fill = state == EffectState.Active ? Theme.Accent : Theme.TextFaint;
            _stateText.Text = (state == EffectState.Active ? "Activo en " : "Instalado en ") + target.Name +
                              (installed.Count > 1 ? $" y {installed.Count - 1} más" : "");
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
            list.Children.Add(Theme.Label($"{hidden} dispositivo(s) desconectado(s) no se muestran.", 11, Theme.TextFaint)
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
        var t = Theme.Column(Theme.Label(title, 13, Theme.Text, FontWeights.SemiBold), Theme.Label(hint, 11, Theme.TextFaint));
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
