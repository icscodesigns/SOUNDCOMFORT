// SoundComfort - entry point: single instance, tray, shortcut and the administrator commands.
// Copyright (c) icscodesings. All rights reserved.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SoundComfort.Core;
using SoundComfort.Core.Registration;

namespace SoundComfort.App;

internal static class Program
{
    private const string MutexName = @"Local\icscodesings.SoundComfort.App";
    private const string ShowEventName = @"Local\icscodesings.SoundComfort.Show";

    [STAThread]
    public static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("es-ES");
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("es-ES");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("es-ES");

        if (args.Length > 0 && args[0].StartsWith("--", StringComparison.Ordinal) && args[0] != "--minimized")
            AttachConsole(-1);  // show text output when started from a terminal

        // Administrator commands (installer, uninstaller, "Dispositivos"): no window at all.
        if (args.Length > 0 && args[0] == RegistrarCommand.Switch) return Elevation.RunHere(args);
        if (args.Contains("--selftest")) return SelfTest.Run(args);
        string? resultFile = ArgAfter(args, "--result");
        if (args.Contains(Setup.InstallSwitch)) return Setup.InstallElevated(resultFile);
        if (args.Contains(Setup.UninstallElevatedSwitch)) return Setup.UninstallElevated(resultFile);
        if (args.Contains(Setup.UninstallSwitch)) return Setup.Uninstall();

        // Run as "SoundComfort-Setup.exe" (outside Program Files): show the one-button installer.
        if (!Setup.RunningFromInstallDir && Setup.HasEmbeddedEffect && !args.Contains("--portable"))
            return RunSetup();

        using var mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            // Already running: bring the existing window to the front.
            try { using var ev = EventWaitHandle.OpenExisting(ShowEventName); ev.Set(); } catch (Exception) { }
            return 0;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Error: " + e.ExceptionObject);
        app.DispatcherUnhandledException += (_, e) =>
        {
            Log.Write("Error: " + e.Exception);
            MessageBox.Show("Algo ha fallado en la ventana de SoundComfort, pero el sonido sigue procesándose.\n\n" + e.Exception.Message,
                            "SoundComfort", MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        };

        var store = SettingsStore.ForCurrentUser();
        using var effect = new EffectConnection();
        var model = new ControlModel(effect, store);
        store.TrySaveEffectSettings(model.Settings);  // the effect reads these when the app is closed
        if (model.Config.StartWithWindows) Autostart.Apply(true);

        var window = new MainWindow(model, new WindowsRegistry(), a => Elevation.RunRegistrarAsync(a));
        bool exiting = false, toldAboutTray = false;
        TrayIcon? tray = null;

        void Exit()
        {
            exiting = true;
            model.StopRecording();
            model.Flush(force: true);
            model.ReleaseEffect();  // the effect lives in audiodg.exe: leave it in pass-through
            window.StopTimer();
            tray?.Dispose();
            window.Close();
            app.Shutdown();
        }

        tray = new TrayIcon(model, () => window.Dispatcher.Invoke(window.ShowFromTray), () => window.Dispatcher.Invoke(Exit));
        window.Closing += (_, e) =>
        {
            if (exiting) return;
            e.Cancel = true;  // closing the window keeps SoundComfort in the tray
            model.Flush(force: true);
            window.Hide();
            if (!toldAboutTray)
            {
                toldAboutTray = true;
                tray.Notify("SoundComfort sigue activo", "Lo tienes en la bandeja del sistema. Haz clic en el icono para abrirlo.");
            }
        };

        // Global shortcut: needs a window handle even when starting hidden.
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        using var hotkey = new GlobalHotkey(hwnd, () =>
        {
            model.ToggleEnabled();
            tray.Notify(model.Settings.Enabled ? "SoundComfort activado" : "SoundComfort desactivado",
                        model.Settings.Enabled ? "Tu sonido vuelve a estar nivelado." : "El audio pasa sin cambios.");
        });
        if (!hotkey.Register(model.Config.Hotkey))
            Log.Write($"No se pudo registrar el atajo {model.Config.Hotkey} (lo usa otro programa o no es válido).");

        // While a volume log is running, Ctrl+Alt+Up/Down mark "too loud"/"too quiet" from anywhere
        // (for example a full-screen film in the browser).
        using var markLoud = new GlobalHotkey(hwnd, () => { model.MarkRecording("alto"); tray.Notify("Marcado: muy alto", "Anotado en el registro de volumen."); }, 0x5344);
        using var markQuiet = new GlobalHotkey(hwnd, () => { model.MarkRecording("bajo"); tray.Notify("Marcado: muy bajo", "Anotado en el registro de volumen."); }, 0x5345);
        model.RecordingChanged += () => window.Dispatcher.BeginInvoke(() =>
        {
            if (model.Recorder is null) { markLoud.Unregister(); markQuiet.Unregister(); return; }
            if (!markLoud.Register("Ctrl+Alt+Up") || !markQuiet.Register("Ctrl+Alt+Down"))
                Log.Write("No se pudieron registrar los atajos de marcas Ctrl+Alt+Flechas (los usa otro programa).");
        });

        // Second instances ask us to show the window.
        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var listener = new Thread(() =>
        {
            while (showEvent.WaitOne())
            {
                if (exiting) return;
                window.Dispatcher.BeginInvoke(window.ShowFromTray);
            }
        }) { IsBackground = true, Name = "SoundComfort.Show" };
        listener.Start();

        bool startHidden = args.Contains("--minimized") && model.Config.StartMinimized && model.Config.FirstRunCompleted;
        if (!startHidden) window.Show();
        app.Run();
        return 0;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    private static string? ArgAfter(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static int RunSetup()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var setup = new SetupWindow();
        setup.Closed += (_, _) => app.Shutdown();
        setup.Show();
        app.Run();
        if (!setup.Installed) return 1;
        try
        {
            var store = SettingsStore.ForCurrentUser();
            store.Save(store.Load() with { StartWithWindows = setup.StartWithWindows });
            Autostart.Apply(false);  // the installed copy writes its own path on start
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Setup.InstalledExe) { UseShellExecute = true });
        }
        catch (Exception e) { Log.Write("Inicio tras instalar: " + e.Message); }
        return 0;
    }
}

/// <summary>
/// "--selftest [carpeta]": builds the window with simulated audio, renders it to PNG images and
/// checks the main interactions. Used by the automatic build on Windows.
/// </summary>
internal static class SelfTest
{
    private sealed class SimulatedEffect : IEffectConnection
    {
        private int _t;
        public AudioSettings Last { get; private set; } = new();
        public EffectState State => EffectState.Active;
        public bool TryReadMeters(out SharedMeters m)
        {
            _t++;
            double phase = _t / 10.0;
            float input = (float)(-30 + 10 * Math.Sin(phase / 3) + (Math.Sin(phase * 1.7) > 0.95 ? 14 : 0));
            float output = Last.Enabled ? (float)(Last.TargetLufs + 1.5 * Math.Sin(phase / 2)) : input + Last.BypassGainDb;
            m = new SharedMeters
            {
                InputShortTermLufs = input,
                OutputShortTermLufs = output,
                InputMomentaryLufs = input,
                OutputMomentaryLufs = output,
                LevelerGainDb = output - input,
                CompressorGainDb = input > -20 ? -4 : 0,
                LimiterGainDb = input > -18 ? -2 : 0,
                VoiceProbability = Math.Sin(phase / 5) > -0.2 ? 0.9f : 0.1f,
                SampleRate = 48000,
                Channels = 2,
                LastUpdateMs = (ulong)Environment.TickCount64,
            };
            return true;
        }
        public void Send(AudioSettings settings) => Last = settings;
        public void Dispose() { }
    }

    public static int Run(string[] args)
    {
        int idx = Array.IndexOf(args, "--selftest");
        string outDir = idx + 1 < args.Length ? args[idx + 1] : Path.Combine(Path.GetTempPath(), "SoundComfort-selftest");
        Directory.CreateDirectory(outDir);
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var registry = DemoRegistry();
            var fx = new SimulatedEffect();
            var model = new ControlModel(fx, null, new AppConfig { FirstRunCompleted = false });
            int failures = 0;
            var report = new System.Text.StringBuilder();
            void Say(string line) { Console.WriteLine(line); report.AppendLine(line); }
            void Check(bool ok, string what) { if (!ok) failures++; Say((ok ? "ok: " : "FALLO: ") + what); }

            var window = new MainWindow(model, registry, a =>
            {
                var code = RegistrarCommand.Run(a, registry, new NoAudio(), out var msg);
                return Task.FromResult(new Elevation.Result(code == 0, msg));
            })
            { Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false };
            window.Show();
            Pump(400);
            Render(window, Path.Combine(outDir, "1-bienvenida.png"));

            model.CompleteFirstRun();
            model.SelectProfile(ProfileId.ClearDialogue);
            Check(model.SavePreset("Series de noche"), "guardar perfil propio");
            model.SelectProfile(ProfileId.CinemaBalanced);
            Check(model.SavePreset("Pelis acción"), "guardar segundo perfil");
            window.Close();
            window = new MainWindow(model, registry, a => Task.FromResult(new Elevation.Result(true, "ok")))
            { Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false };
            // Simulated half hour of a film (quiet dialogue, action, music) so the charts show something.
            var rnd = new Random(7);
            for (int i = 0; i < 18000; i++)
            {
                double t = i / 10.0;
                double scene = Math.Sin(t / 40) * 10 + Math.Sin(t / 7) * 4;
                float inp = (float)(-30 + scene + rnd.NextDouble() * 3);
                float outp = (float)(-20 + (inp + 30) * 0.15 + rnd.NextDouble());
                bool talk = Math.Sin(t / 9) > 0.1;
                if (i % 900 > 860) { model.History.Add(float.NaN, float.NaN, float.NaN, float.NaN); continue; }
                model.History.Add(inp, outp, outp - inp, talk ? 70 + (float)rnd.NextDouble() * 25 : (float)rnd.NextDouble() * 30);
            }
            window.Show();
            Pump(3500);  // let the meters and history fill
            Render(window, Path.Combine(outDir, "2-principal.png"));
            RenderFullContent(window, Path.Combine(outDir, "2b-principal-completa.png"));
            Say(ContentFits(window) ? "info: todo cabe sin desplazarse" : $"info: hace falta desplazarse (ventana de {window.ActualHeight:0} px)");

            window.HoverChartForTest();
            window.ExpandAll();
            Pump(300);
            RenderFullContent(window, Path.Combine(outDir, "2d-principal-desplegada.png"));
            window.Width = 1340;
            window.Height = 900;
            Pump(400);
            RenderFullContent(window, Path.Combine(outDir, "2c-principal-ancha.png"));
            window.Width = 1020;
            Pump(400);
            RenderFullContent(window, Path.Combine(outDir, "6b-tres-columnas.png"));
            window.Width = 860;
            Pump(400);
            RenderFullContent(window, Path.Combine(outDir, "6-ventana-media.png"));
            window.Width = 600;
            Pump(400);
            RenderFullContent(window, Path.Combine(outDir, "5-ventana-estrecha.png"));
            window.Width = 430;
            window.Height = 760;
            Pump(400);
            RenderFullContent(window, Path.Combine(outDir, "5b-ventana-muy-estrecha.png"));
            window.Width = 380;
            window.Height = 640;
            Pump(400);
            Render(window, Path.Combine(outDir, "5c-minima.png"));
            window.Width = 1920;
            window.Height = 1080;
            Pump(400);
            Render(window, Path.Combine(outDir, "7-pantalla-completa.png"));
            string[] names = { "todo", "escuchar", "ajustes", "perfiles", "registro" };
            foreach (var (w, h) in new[] { (1340, 900), (860, 900), (430, 760) })
            {
                window.Width = w;
                window.Height = h;
                for (int i = 1; i < names.Length; i++)
                {
                    window.ShowSectionForTest(i);
                    Pump(600);
                    RenderFullContent(window, Path.Combine(outDir, $"8-{names[i]}-{w}.png"));
                }
                window.ShowSectionForTest(0);
                Pump(300);
            }
            Check(NothingCut(window), "ningún panel se sale de la ventana");
            window.Width = 1340;
            window.Height = 560;
            Pump(400);
            Render(window, Path.Combine(outDir, "2e-ancha-y-baja.png"));
            Check(window.AllInfoFilled(), "todos los iconos de información tienen su explicación");
            window.Height = 900;
            window.Width = 1100;
            Pump(300);

            var showDevices = typeof(MainWindow).GetMethod("ShowDevices", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            showDevices?.Invoke(window, null);
            Pump(300);
            Render(window, Path.Combine(outDir, "4-dispositivos.png"));
            var hide = typeof(MainWindow).GetMethod("HideOverlay", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            hide?.Invoke(window, null);

            model.SelectProfile(ProfileId.NightLowVolume);
            Check(fx.Last.TargetLufs == -26f, "perfil nocturno enviado al efecto");
            model.SetComfortLevel(8);
            Check(fx.Last.TargetLufs == -16f && model.Settings.Profile == ProfileId.Custom, "nivel 8 = −16 LUFS y perfil personalizado");
            model.CompareOriginal(true);
            Check(!fx.Last.Enabled, "A/B envía el original");
            model.CompareOriginal(false);
            Check(fx.Last.Enabled, "A/B vuelve al procesado");
            model.SetEnabled(false);
            Pump(300);
            Render(window, Path.Combine(outDir, "3-desactivado.png"));
            model.SetEnabled(true);
            Check(HotkeyGesture.TryParse(model.Config.Hotkey, out _), "atajo por defecto válido");

            window.Close();
            app.Shutdown();
            Say(failures == 0 ? "Autoprueba superada." : $"{failures} comprobaciones fallidas.");
            File.WriteAllText(Path.Combine(outDir, "resultado.txt"), report.ToString());
            return failures == 0 ? 0 : 1;
        }
        catch (Exception e)
        {
            Console.WriteLine("FALLO: " + e);
            try { File.WriteAllText(Path.Combine(outDir, "resultado.txt"), "FALLO: " + e); } catch (Exception) { }
            return 1;
        }
    }

    private sealed class NoAudio : IAudioServiceControl { public void Restart() { } }

    private static MemoryRegistry DemoRegistry()
    {
        var r = new MemoryRegistry();
        void Device(string id, string name, string adapter, bool isDefault)
        {
            var key = $@"{EffectRegistrar.RenderRoot}\{id}";
            r.Set(key, "DeviceState", RegValue.Dword(1));
            r.Set(key + @"\Properties", EffectRegistrar.FriendlyName, RegValue.Str(name));
            r.Set(key + @"\Properties", EffectRegistrar.AdapterName, RegValue.Str(adapter));
            if (isDefault)
            {
                var t = new byte[16];
                BitConverter.GetBytes((ushort)2026).CopyTo(t, 0);
                BitConverter.GetBytes((ushort)1).CopyTo(t, 2);
                BitConverter.GetBytes((ushort)1).CopyTo(t, 6);
                r.Set(key, "Role:0", new RegValue(RegValueKind.Binary, t));
            }
        }
        Device("{0.0.0.00000000}.{11111111-1111-1111-1111-111111111111}", "Altavoces", "Realtek(R) Audio", true);
        Device("{0.0.0.00000000}.{22222222-2222-2222-2222-222222222222}", "Auriculares", "USB Audio", false);
        return r;
    }

    private static void Pump(int ms)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.Background, new Action(() => frame.Continue = false));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            Thread.Sleep(15);
        }
    }

    private static ScrollViewer? Scroller(Window w) => (w as MainWindow)?.MainScroller;

    /// <summary>Every visible tile lies inside the scrolled content horizontally (nothing cut at the sides).</summary>
    private static bool NothingCut(Window w)
    {
        if (Scroller(w)?.Content is not FrameworkElement content) return false;
        foreach (var tile in FindTiles(content))
        {
            if (tile.Visibility != Visibility.Visible) continue;
            var p = tile.TranslatePoint(new Point(0, 0), content);
            if (p.X < -1 || p.X + tile.ActualWidth > content.ActualWidth + 1) return false;
        }
        return true;
    }

    private static IEnumerable<FrameworkElement> FindTiles(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is SoundComfort.App.Controls.TileGrid grid)
            {
                foreach (UIElement t in grid.Children) if (t is FrameworkElement fe) yield return fe;
                yield break;
            }
            foreach (var f in FindTiles(c)) yield return f;
        }
    }

    private static bool ContentFits(Window w) => Scroller(w) is { } sv && sv.ExtentHeight <= sv.ViewportHeight + 1;

    private static void RenderFullContent(Window w, string path)
    {
        if (Scroller(w)?.Content is not FrameworkElement content) return;
        double width = content.ActualWidth, height = content.ActualHeight;
        var bmp = new RenderTargetBitmap((int)(width * 1.5), (int)(height * 1.5), 144, 144, PixelFormats.Pbgra32);
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen()) dc.DrawRectangle(Theme.Room, null, new Rect(0, 0, width, height));
        bmp.Render(bg);
        var brush = new VisualBrush(content) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen()) dc.DrawRectangle(brush, null, new Rect(0, 0, width, height));
        bmp.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        enc.Save(f);
        Console.WriteLine($"captura completa: {path} ({width:0}x{height:0})");
    }

    private static void Render(Window w, string path)
    {
        var root = (FrameworkElement)w.Content;
        root.Measure(new Size(w.ActualWidth, w.ActualHeight));
        root.Arrange(new Rect(0, 0, w.ActualWidth, w.ActualHeight));
        var bmp = new RenderTargetBitmap((int)(w.ActualWidth * 1.5), (int)(w.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen()) dc.DrawRectangle(Theme.Room, null, new Rect(0, 0, w.ActualWidth, w.ActualHeight));
        bmp.Render(bg);
        bmp.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        enc.Save(f);
        Console.WriteLine("captura: " + path);
    }
}
