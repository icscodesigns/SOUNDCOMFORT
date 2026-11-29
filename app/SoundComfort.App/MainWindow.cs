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
    private readonly ComfortDial _dial = new();
    private readonly Dictionary<ProfileId, ActionButton> _chips = new();
    private readonly TextBlock _profileDescription = Theme.Label("", 12, Theme.TextMuted);

    // Meters.
    private readonly LevelMeter _inMeter = new(Theme.InputLine);
    private readonly LevelMeter _outMeter = new(Theme.AccentGradient);
    private readonly TextBlock _inValue = Theme.Label("", 12, Theme.TextMuted);
    private readonly TextBlock _outValue = Theme.Label("", 12, Theme.Text, FontWeights.SemiBold);
    private readonly (Border Box, TextBlock Text) _voicePill = Pill(Theme.IconMic, "Voz");
    private readonly (Border Box, TextBlock Text) _gainPill = Pill(Theme.IconEar, "Ganancia");
    private readonly (Border Box, TextBlock Text) _peakPill = Pill(Theme.IconWarning, "Picos");
    private readonly HistoryGraph _graph = new();

    // Fine adjustments.
    private readonly ModernSlider _intensity = new(0, 1, 0.05);
    private readonly ModernSlider _compression = new(0, 1, 0.05);
    private readonly ModernSlider _dialog = new(0, 1, 0.05);
    private readonly ModernSlider _volume = new(0, 100, 1);
    private readonly ModernSlider _maxBoost = new(0, 32, 1);
    private readonly ModernSlider _riseSpeed = new(0, 1, 0.05);
    private readonly TextBlock _maxBoostValue = Theme.Label("", 12, Theme.Accent, FontWeights.SemiBold);
    private readonly TextBlock _riseSpeedValue = Theme.Label("", 12, Theme.Accent, FontWeights.SemiBold);
    private readonly ModernSlider _ceiling = new(-6, -1, 0.5);
    private readonly ToggleSwitch _peaks = new("Protección de picos", 40, 22);
    private readonly TextBlock _intensityValue = Theme.Label("", 12, Theme.Accent, FontWeights.SemiBold);
    private readonly TextBlock _compressionValue = Theme.Label("", 12, Theme.Accent, FontWeights.SemiBold);
    private readonly TextBlock _dialogValue = Theme.Label("", 12, Theme.Accent, FontWeights.SemiBold);
    private readonly TextBlock _volumeValue = Theme.Label("", 12, Theme.Accent, FontWeights.SemiBold);
    private readonly TextBlock _ceilingValue = Theme.Label("", 12, Theme.Accent, FontWeights.SemiBold);

    private readonly Dictionary<Setting, TextBlock> _help = new();
    private TextBlock Help(Setting k) =>
        _help.TryGetValue(k, out var t) ? t : _help[k] = Theme.Label("", 11, Theme.TextMuted).With(x => x.LineHeight = 15);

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
        Width = Math.Min(1100, SystemParameters.WorkArea.Width - 24);
        Height = Math.Min(860, Math.Max(480, SystemParameters.WorkArea.Height - 24));
        MinWidth = 520;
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

        // Dashboard: one tile per job, on a grid of 4 / 2 / 1 columns depending on the width.
        // Order: level, profiles, live meters, then one tile per adjustment, then the log.
        _tiles.Add(BuildLevelTile(), 1, 1);
        _tiles.Add(BuildProfilesTile(), 1, 1);
        _tiles.Add(BuildNowCard(), 2, 2);
        _tiles.Add(SliderTile("Intensidad", "Para que el volumen no cambie entre escenas", Theme.IconEar, _intensity, _intensityValue, Setting.Intensity), 1, 1);
        _tiles.Add(SliderTile("Compresión", "Para que las explosiones no sobresalten y los susurros se oigan", "\uE9E9", _compression, _compressionValue, Setting.Compression), 1, 1);
        _tiles.Add(SliderTile("Prioridad de diálogos", "Para entender mejor las voces", Theme.IconMic, _dialog, _dialogValue, Setting.Dialog), 1, 1);
        _tiles.Add(SliderTile("Subida máxima", "Para que las voces y escenas flojas no se suban de más", "\uE74A", _maxBoost, _maxBoostValue, Setting.MaxBoost), 1, 1);
        _tiles.Add(SliderTile("Rapidez de subida", "Para que los diálogos se recuperen antes tras una escena fuerte", "\uE916", _riseSpeed, _riseSpeedValue, Setting.RiseSpeed), 1, 1);
        _tiles.Add(SliderTile("Volumen de salida", "Para bajar el volumen sin tocar el de Windows", Theme.IconSpeaker, _volume, _volumeValue, Setting.Volume), 1, 1);
        _tiles.Add(BuildPeaksTile(), 2, 1);
        _tiles.Add(BuildRecordTile(), 2, 1);

        _banner.Margin = new Thickness(0, 0, 0, 14);
        var content = new StackPanel { Margin = new Thickness(20, 4, 20, 20), Children = { _banner, _tiles } };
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
        _tiles.Columns = width >= 1060 ? 4 : width >= 700 ? 2 : 1;
    }

    /// <summary>A tile: icon + title on top, then its content.</summary>
    private static Border Tile(string title, string? icon, UIElement body, UIElement? headerRight = null)
    {
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        if (headerRight is not null)
        {
            DockPanel.SetDock(headerRight, Dock.Right);
            head.Children.Add(headerRight);
        }
        var label = Theme.Label(title.ToUpperInvariant(), 11, Theme.TextFaint, FontWeights.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        if (icon is not null)
        {
            var i = Theme.Icon(icon, 13, Theme.Accent);
            i.Margin = new Thickness(0, 0, 8, 0);
            head.Children.Add(Theme.Row(i, label));
        }
        else head.Children.Add(label);
        return Theme.CardBox(new DockPanel { Children = { head.With(h => DockPanel.SetDock(h, Dock.Top)), body } }, new Thickness(18, 16, 18, 16));
    }

    private UIElement BuildTitleBar()
    {
        var bar = new DockPanel { Margin = new Thickness(20, 0, 8, 0), LastChildFill = true };
        var logo = new Image { Source = LoadLogo(), Width = 22, Height = 22, Margin = new Thickness(0, 0, 10, 0) };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        var name = Theme.Label("SoundComfort", 15, Theme.Text, FontWeights.SemiBold);
        name.VerticalAlignment = VerticalAlignment.Center;
        var brand = Theme.Row(logo, name);
        brand.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(brand, Dock.Left);
        bar.Children.Add(brand);

        var min = new ActionButton("", ButtonKind.Ghost, Theme.IconMinimize) { Width = 44, Height = 36, Padding = new Thickness(0) };
        min.Click += () => WindowState = WindowState.Minimized;
        var close = new ActionButton("", ButtonKind.Ghost, Theme.IconClose) { Width = 44, Height = 36, Padding = new Thickness(0) };
        close.Click += Close;
        close.ToolTip = "Cerrar (SoundComfort sigue funcionando en la bandeja)";
        foreach (var b in new[] { min, close }) WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        _devicesButton.Margin = new Thickness(0, 0, 8, 0);
        _devicesButton.Padding = new Thickness(12, 6, 14, 6);
        WindowChrome.SetIsHitTestVisibleInChrome(_devicesButton, true);
        _maximize = new ActionButton("", ButtonKind.Ghost, "\uE922") { Width = 44, Height = 36, Padding = new Thickness(0), ToolTip = "Maximizar" };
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
            Background = Theme.Card,
            BorderBrush = Theme.CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 5, 14, 5),
            Margin = new Thickness(0, 0, 12, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Child = Theme.Row(_stateDot, _stateText),
        };
        bar.Children.Add(state);
        return bar;
    }

    private UIElement BuildLevelTile()
    {
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _headline.FontSize = 19;
        var texts = Theme.Column(_headline, _detail.With(d => d.Margin = new Thickness(0, 4, 0, 0)));
        head.Children.Add(texts);
        _power.VerticalAlignment = VerticalAlignment.Top;
        _power.Margin = new Thickness(12, 2, 0, 0);
        _power.ToolTip = $"Activar o desactivar ({_model.Config.Hotkey})";
        Grid.SetColumn(_power, 1);
        head.Children.Add(_power);

        var minus = RoundButton(Theme.IconMinus, "Bajar nivel");
        minus.Click += () => _model.SetComfortLevel(_model.ComfortLevel - 0.5f);
        var plus = RoundButton(Theme.IconAdd, "Subir nivel");
        plus.Click += () => _model.SetComfortLevel(_model.ComfortLevel + 0.5f);
        // The dial alone on its line (tiles can be narrow); − and + flank the caption below it.
        _dial.HorizontalAlignment = HorizontalAlignment.Center;
        _dial.Margin = new Thickness(0, 10, 0, 0);
        var dialRow = (UIElement)_dial;
        minus.VerticalAlignment = plus.VerticalAlignment = VerticalAlignment.Center;
        var captionText = Theme.Label("Nivel de confort", 13, Theme.Text, FontWeights.SemiBold);
        captionText.VerticalAlignment = VerticalAlignment.Center;
        captionText.Margin = new Thickness(14, 0, 14, 0);
        var caption = Theme.Row(minus, captionText, plus);
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        caption.Margin = new Thickness(0, 4, 0, 4);
        var hint = Help(Setting.Comfort);
        hint.TextAlignment = TextAlignment.Center;
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.Margin = new Thickness(0, 2, 0, 0);
        return Tile("Nivel", Theme.IconSpeaker, Theme.Column(head, dialRow, caption, hint));
    }

    private readonly WrapPanel _userChips = new();
    private readonly TextBox _presetName = new();
    private readonly ActionButton _savePreset = new("Guardar", ButtonKind.Primary);
    private readonly TextBlock _presetHint = Theme.Label("", 11, Theme.TextMuted);

    private UIElement BuildProfilesTile()
    {
        var chips = new WrapPanel();
        foreach (var p in Profiles.All)
        {
            var chip = new ActionButton(p.Name, ButtonKind.Chip) { Margin = new Thickness(0, 0, 6, 6), ToolTip = p.Description };
            chip.Click += () => _model.SelectProfile(p.Id);
            _chips[p.Id] = chip;
            chips.Children.Add(chip);
        }
        _profileDescription.Margin = new Thickness(0, 4, 0, 14);

        // Saving: type a name and press Guardar (or Enter). Same name = overwrite.
        _presetName.FontFamily = Theme.Font;
        _presetName.FontSize = 13;
        _presetName.Foreground = Theme.Text;
        _presetName.CaretBrush = Theme.Accent;
        _presetName.Background = Theme.Raised;
        _presetName.BorderBrush = Theme.CardBorder;
        _presetName.BorderThickness = new Thickness(1);
        _presetName.Padding = new Thickness(8, 6, 8, 6);
        _presetName.VerticalContentAlignment = VerticalAlignment.Center;
        _presetName.MaxLength = ControlModel.MaxPresetName;
        _presetName.ToolTip = "Nombre para tus ajustes actuales";
        System.Windows.Automation.AutomationProperties.SetName(_presetName, "Nombre del perfil");
        _presetName.KeyDown += (_, e) => { if (e.Key == Key.Enter) SavePreset(); };
        _savePreset.Margin = new Thickness(8, 0, 0, 0);
        _savePreset.Padding = new Thickness(14, 6, 14, 6);
        _savePreset.Click += SavePreset;

        // Placeholder shown while the name box is empty.
        var placeholder = Theme.Label("Nombre para tus ajustes actuales…", 13, Theme.TextFaint);
        placeholder.IsHitTestVisible = false;
        placeholder.VerticalAlignment = VerticalAlignment.Center;
        placeholder.Margin = new Thickness(11, 0, 0, 0);
        _presetName.TextChanged += (_, _) => placeholder.Visibility = _presetName.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var nameBox = new Grid { Children = { _presetName, placeholder } };
        var saveRow = new DockPanel { Children = { _savePreset.With(b => DockPanel.SetDock(b, Dock.Right)), nameBox } };
        _userChips.Margin = new Thickness(0, 0, 0, 4);
        _presetHint.Margin = new Thickness(0, 6, 0, 0);
        RebuildUserPresets();
        var body = Theme.Column(chips, _profileDescription,
            Theme.Heading("Mis perfiles").With(h => h.Margin = new Thickness(0, 0, 0, 8)), _userChips, saveRow, _presetHint);
        return Tile("Perfiles", "\uE8F1", body);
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

    private void RebuildUserPresets()
    {
        _userChips.Children.Clear();
        var active = _model.Settings.PresetName;
        foreach (var p in _model.UserPresets)
        {
            var name = p.Name;
            var chip = new ActionButton(name, ButtonKind.Chip) { IsSelected = name == active, ToolTip = "Aplicar tus ajustes guardados" };
            chip.Click += () => _model.ApplyPreset(name);
            var del = new ActionButton("", ButtonKind.Ghost, Theme.IconClose)
            {
                Width = 26, Height = 26, Padding = new Thickness(0), Margin = new Thickness(0, 0, 8, 0), ToolTip = $"Borrar «{name}»",
            };
            System.Windows.Automation.AutomationProperties.SetName(del, $"Borrar {name}");
            del.Click += () => { _model.DeletePreset(name); _presetHint.Text = $"Borrado «{name}»."; };
            var pair = Theme.Row(chip, del);
            pair.Margin = new Thickness(0, 0, 0, 6);
            _userChips.Children.Add(pair);
        }
        if (_model.UserPresets.Count == 0)
            _userChips.Children.Add(Theme.Label("Ajusta el sonido a tu gusto y guárdalo aquí con un nombre.", 12, Theme.TextMuted).With(t => t.Margin = new Thickness(0, 0, 0, 8)));
        _userChipsKey = string.Join("\n", _model.UserPresets.Select(x => x.Name)) + "|" + active;
    }

    private string _userChipsKey = "";

    private UIElement BuildNowCard()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
        AddMeterRow(grid, 0, "Original", _inMeter, _inValue);
        AddMeterRow(grid, 1, "Resultado", _outMeter, _outValue);

        var pills = Theme.Row(_voicePill.Box, _gainPill.Box, _peakPill.Box);
        pills.Margin = new Thickness(0, 12, 0, 14);

        var legend = Theme.Row(
            LegendLine(Theme.InputLine), Theme.Label("Original", 11, Theme.TextMuted),
            LegendLine(Theme.Accent).With(l => l.Margin = new Thickness(14, 0, 6, 0)), Theme.Label("Con SoundComfort", 11, Theme.TextMuted),
            new Border { Width = 14, Height = 8, Background = Theme.AccentSoft, Margin = new Thickness(14, 0, 6, 0), CornerRadius = new CornerRadius(2) },
            Theme.Label("Tu zona de confort · últimos 30 s", 11, Theme.TextMuted));
        legend.Margin = new Thickness(0, 8, 0, 0);
        foreach (UIElement c in legend.Children) if (c is FrameworkElement f) f.VerticalAlignment = VerticalAlignment.Center;

        _compare.ToolTip = "Mientras lo mantienes oyes el sonido sin procesar, al mismo volumen, para notar la diferencia";
        _compare.Padding = new Thickness(12, 6, 14, 6);
        _compare.Margin = new Thickness(0, -6, 0, 6);
        _compare.Margin = new Thickness(0, -8, 0, -6);
        // The graph takes whatever height the row gives the tile (rows are as tall as their tallest tile).
        _graph.Height = double.NaN;
        _graph.MinHeight = 96;
        var body = new DockPanel();
        foreach (var top in new UIElement[] { grid, pills }) { DockPanel.SetDock(top, Dock.Top); body.Children.Add(top); }
        DockPanel.SetDock(legend, Dock.Bottom);
        body.Children.Add(legend);
        body.Children.Add(_graph);
        return Tile("Ahora mismo", Theme.IconPlay, body, _compare);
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
        foreach (var b in new[] { _record, _markLoud, _markQuiet, _openLogs }) b.Margin = new Thickness(0, 0, 8, 6);
        var buttons = new WrapPanel { Children = { _record, _markLoud, _markQuiet, _openLogs } };
        _recordStatus.Margin = new Thickness(0, 0, 0, 0);
        UpdateRecordRow();
        return Tile("Registro de volumen", "\uE7C8", Theme.Column(buttons, _recordStatus));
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

    private static void AddMeterRow(Grid grid, int row, string label, LevelMeter meter, TextBlock value)
    {
        var l = Theme.Label(label, 12, Theme.TextMuted);
        l.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRow(l, row);
        grid.Children.Add(l);
        meter.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRow(meter, row);
        Grid.SetColumn(meter, 1);
        grid.Children.Add(meter);
        value.VerticalAlignment = VerticalAlignment.Center;
        value.HorizontalAlignment = HorizontalAlignment.Right;
        value.TextWrapping = TextWrapping.NoWrap;
        Grid.SetRow(value, row);
        Grid.SetColumn(value, 2);
        grid.Children.Add(value);
    }

    private Border SliderTile(string title, string hint, string icon, ModernSlider slider, TextBlock value, Setting setting)
    {
        value.TextWrapping = TextWrapping.NoWrap;
        value.FontSize = 13;
        System.Windows.Automation.AutomationProperties.SetName(slider, title);
        slider.ToolTip = hint;
        slider.Margin = new Thickness(0, 0, 0, 4);
        return Tile(title, icon, Theme.Column(slider, Help(setting)), value);
    }

    private UIElement BuildPeaksTile()
    {
        _peaks.HorizontalAlignment = HorizontalAlignment.Left;
        _peaks.VerticalAlignment = VerticalAlignment.Center;
        _ceiling.ToolTip = "Hasta dónde pueden llegar los golpes fuertes";
        System.Windows.Automation.AutomationProperties.SetName(_ceiling, "Techo de picos");
        _ceilingValue.TextWrapping = TextWrapping.NoWrap;
        var left = Theme.Column(Help(Setting.PeakProtection));
        var ceilingHead = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(_ceilingValue, Dock.Right);
        ceilingHead.Children.Add(_ceilingValue);
        ceilingHead.Children.Add(Theme.Label("Techo de picos", 13, Theme.Text, FontWeights.SemiBold));
        _ceiling.Margin = new Thickness(0, 0, 0, 4);
        var right = Theme.Column(ceilingHead, _ceiling, Help(Setting.Ceiling));
        var grid = new UniformGrid { Columns = 2 };
        left.Margin = new Thickness(0, 0, 10, 0);
        right.Margin = new Thickness(10, 0, 0, 0);
        grid.Children.Add(left);
        grid.Children.Add(right);
        _peaksGrid = grid;
        return Tile("Protección de picos", Theme.IconWarning, grid, _peaks);
    }

    private UniformGrid? _peaksGrid;

    private static (Border, TextBlock) Pill(string icon, string text)
    {
        var t = Theme.Label(text, 12, Theme.TextMuted, FontWeights.SemiBold);
        t.TextWrapping = TextWrapping.NoWrap;
        var i = Theme.Icon(icon, 12, Theme.TextMuted);
        i.Margin = new Thickness(0, 0, 6, 0);
        var b = new Border
        {
            Background = Theme.Raised,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 4, 12, 4),
            Margin = new Thickness(0, 0, 8, 0),
            Child = Theme.Row(i, t),
        };
        return (b, t);
    }

    private static void SetPill((Border Box, TextBlock Text) pill, string text, bool active, Brush? activeBrush = null, Brush? activeBack = null)
    {
        pill.Text.Text = text;
        var fg = active ? activeBrush ?? Theme.Accent : Theme.TextMuted;
        pill.Text.Foreground = fg;
        if (pill.Box.Child is StackPanel sp && sp.Children[0] is TextBlock icon) icon.Foreground = fg;
        pill.Box.Background = active ? activeBack ?? Theme.AccentSoft : Theme.Raised;
    }

    private static Border LegendLine(Brush b) => new()
    {
        Width = 14, Height = 3, Background = b, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 6, 0),
    };

    private static ActionButton RoundButton(string icon, string name)
    {
        var b = new ActionButton("", ButtonKind.Normal, icon)
        {
            Width = 38, Height = 38, Padding = new Thickness(0), CornerRadius = new CornerRadius(19), ToolTip = name,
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
        _dial.LevelChanged += v => _model.SetComfortLevel((float)v);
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
        _dial.Level = _model.ComfortLevel;
        foreach (var (id, chip) in _chips) chip.IsSelected = id == s.Profile && s.PresetName is null;
        _profileDescription.Text = (s.PresetName is { } preset ? $"Tu perfil «{preset}»" : Profiles.Info(s.Profile).Description) + ". " + ProfileSummary(s);
        if (_userChipsKey != string.Join("\n", _model.UserPresets.Select(x => x.Name)) + "|" + s.PresetName) RebuildUserPresets();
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
        _outMeter.Target = s.TargetLufs;
        Help(Setting.Comfort).Text = s.CapMode
            ? $"Si lo subes: permites sonidos más fuertes.\nSi lo bajas: nada sonará más fuerte que este nivel, aunque haya explosiones.\nAhora: techo en el nivel {_model.ComfortLevel:0.#}."
            : SettingHelp.Full(Setting.Comfort, _model.ComfortLevel) + "\nEl punto blanco del dial indica cómo suena ahora.";
        Help(Setting.Intensity).Text = s.CapMode
            ? $"Si lo subes: los diálogos y pasajes bajos se oyen mejor (nunca por encima del techo).\nSi lo bajas: lo bajo se queda como en el original.\nAhora: lo bajo sube como mucho {Math.Min(15 * s.Intensity, s.MaxBoostDb):0}\u00A0dB."
            : SettingHelp.Full(Setting.Intensity, s.Intensity);
        Help(Setting.Compression).Text = SettingHelp.Full(Setting.Compression, s.Compression);
        Help(Setting.Dialog).Text = SettingHelp.Full(Setting.Dialog, s.Dialog);
        Help(Setting.MaxBoost).Text = SettingHelp.Full(Setting.MaxBoost, s.MaxBoostDb);
        Help(Setting.RiseSpeed).Text = SettingHelp.Full(Setting.RiseSpeed, s.RiseSpeed);
        Help(Setting.Volume).Text = SettingHelp.Full(Setting.Volume, _model.VolumePercent);
        Help(Setting.PeakProtection).Text = SettingHelp.Full(Setting.PeakProtection, s.PeakProtection ? 1 : 0);
        Help(Setting.Ceiling).Text = s.PeakProtection ? SettingHelp.Full(Setting.Ceiling, s.CeilingDb) : "Solo funciona con la protección de picos activada.\nActívala para poder ajustarlo.";
        _syncing = false;
    }

    /// <summary>What a profile actually sets, so the user sees what choosing it changes.</summary>
    private static string ProfileSummary(AudioSettings s) => s.CapMode
        ? $"Techo en nivel {Scales.LufsToComfort(s.TargetLufs):0.#}: lo que lo supere se baja al momento; " +
          $"lo más bajo sube como mucho {Math.Min(15 * s.Intensity, s.MaxBoostDb):0} dB (intensidad y subida máxima). Si mueves un ajuste pasa a Personalizado, con el techo activo."
        : $"Fija nivel {Scales.LufsToComfort(s.TargetLufs):0.#}, intensidad {Scales.Percent(s.Intensity)}, " +
        $"compresión {Scales.CompressionWord(s.Compression).ToLowerInvariant()} diálogos {Scales.Percent(s.Dialog)}, " +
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

        _inMeter.Update(hasSound ? m.InputShortTermLufs : LevelMeter.MinLufs);
        _outMeter.Update(hasSound ? m.OutputShortTermLufs : LevelMeter.MinLufs);
        _inValue.Text = hasSound ? Lufs(m.InputShortTermLufs) : "—";
        _outValue.Text = hasSound ? Lufs(m.OutputShortTermLufs) : "—";
        _dial.NowLevel = hasSound && !_model.ComparingOriginal ? Scales.LufsToComfort(m.OutputShortTermLufs) : null;

        SetPill(_voicePill, snap.VoiceDetected ? "Voz detectada" : "Sin voz", snap.VoiceDetected);
        float gain = snap.TotalGainDb;
        SetPill(_gainPill, hasSound && s.Enabled ? $"Ajuste {Scales.SignedDb(gain)}" : "Ajuste 0 dB", hasSound && Math.Abs(gain) >= 1);
        float peak = m.LimiterGainDb + m.CompressorGainDb;
        bool containing = hasSound && s.Enabled && peak < -2f;
        SetPill(_peakPill, containing ? $"Conteniendo {Scales.SignedDb(peak)}" : "Picos bajo control", containing, Theme.Warning, Theme.WarningSoft);

        _graph.Update(_model.InputHistory, _model.OutputHistory, _model.HistoryHead, s.TargetLufs);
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
            Bullet("Elige tu nivel de confort en el dial: el volumen se mantendrá cerca de ese punto."),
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
