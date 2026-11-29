// SoundComfort - the same executable is also its own installer and uninstaller:
// "SoundComfort-Setup.exe" shows a one-button setup, copies itself to Program Files,
// registers the audio effect and activates it on the default device. One administrator prompt.
// Copyright (c) icscodesings. All rights reserved.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using Microsoft.Win32;
using SoundComfort.App.Controls;
using SoundComfort.Core;
using SoundComfort.Core.Registration;

namespace SoundComfort.App;

internal static class Setup
{
    public const string InstallSwitch = "--install-elevated", UninstallSwitch = "--uninstall", UninstallElevatedSwitch = "--uninstall-elevated";
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\SoundComfort";
    private const string DllName = "SoundComfortApo.dll", ExeName = "SoundComfort.exe";
    private const string DllResource = "SoundComfort.App.SoundComfortApo.dll";

    public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "SoundComfort");
    public static string InstalledExe => Path.Combine(InstallDir, ExeName);
    public static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SoundComfort");

    public static bool IsInstalled => File.Exists(InstalledExe);

    public static bool RunningFromInstallDir =>
        string.Equals(Path.GetDirectoryName(Environment.ProcessPath), InstallDir, StringComparison.OrdinalIgnoreCase);

    public static bool HasEmbeddedEffect => Assembly.GetExecutingAssembly().GetManifestResourceInfo(DllResource) is not null;

    private static string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.1.0";

    // ---- elevated part ----------------------------------------------------------------------

    public static int InstallElevated(string? resultFile)
    {
        string message;
        int code;
        try
        {
            StopOtherInstances();
            Directory.CreateDirectory(InstallDir);
            File.Copy(Environment.ProcessPath!, InstalledExe, overwrite: true);
            WriteEffectDll(Path.Combine(InstallDir, DllName));
            RunHidden("regsvr32.exe", $"/s \"{Path.Combine(InstallDir, DllName)}\"", throwOnError: true);
            CreateDataDir();
            WriteUninstallEntry();
            CreateShortcut();
            code = RegistrarCommand.Run(new[] { "install-default" }, new WindowsRegistry(), new AudioService(), out message);
            if (code != RegistrarCommand.Ok) message = "SoundComfort se ha instalado, pero no se pudo activar en tu salida de audio: " + message;
            else message = "Instalado. " + message;
            code = RegistrarCommand.Ok;
        }
        catch (Exception e)
        {
            message = "No se pudo instalar: " + e.Message;
            code = RegistrarCommand.Failed;
        }
        Log.Write("install -> " + message);
        WriteResult(resultFile, message);
        return code;
    }

    public static int UninstallElevated(string? resultFile)
    {
        string message = "SoundComfort se ha desinstalado y tus dispositivos están como antes.";
        int code = 0;
        try
        {
            StopOtherInstances();
            // Restores every device and restarts the audio service, which unloads the effect.
            int r = RegistrarCommand.Run(new[] { "uninstall-all" }, new WindowsRegistry(), new AudioService(), out var regMsg);
            if (r != RegistrarCommand.Ok) Log.Write("uninstall-all: " + regMsg);
            var dll = Path.Combine(InstallDir, DllName);
            if (File.Exists(dll)) RunHidden("regsvr32.exe", $"/u /s \"{dll}\"", throwOnError: false);
            Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false);
            Registry.LocalMachine.DeleteSubKeyTree(EffectRegistrar.AppRoot, false);
            var lnk = ShortcutPath;
            if (File.Exists(lnk)) File.Delete(lnk);
            try { Directory.Delete(DataDir, true); } catch (Exception) { }
            // This program runs from the folder it removes: finish the deletion after it exits.
            RunHidden("cmd.exe", $"/c ping 127.0.0.1 -n 4 >nul & rmdir /s /q \"{InstallDir}\"", throwOnError: false, wait: false);
        }
        catch (Exception e)
        {
            message = "No se pudo desinstalar del todo: " + e.Message;
            code = RegistrarCommand.Failed;
        }
        Log.Write("uninstall -> " + message);
        WriteResult(resultFile, message);
        return code;
    }

    private static void WriteResult(string? file, string message)
    {
        if (file is null) { Console.WriteLine(message); return; }
        try { File.WriteAllText(file, message); } catch (Exception) { }
    }

    private static void StopOtherInstances()
    {
        int me = Environment.ProcessId;
        foreach (var p in Process.GetProcessesByName("SoundComfort").Concat(Process.GetProcessesByName("SoundComfort-Setup")))
        {
            try
            {
                if (p.Id != me && string.Equals(Path.GetDirectoryName(p.MainModule?.FileName), InstallDir, StringComparison.OrdinalIgnoreCase))
                {
                    p.Kill();
                    p.WaitForExit(5000);
                }
            }
            catch (Exception) { }
            finally { p.Dispose(); }
        }
    }

    private static void WriteEffectDll(string path)
    {
        using var src = Assembly.GetExecutingAssembly().GetManifestResourceStream(DllResource)
                        ?? throw new InvalidOperationException("Este instalador no contiene el efecto de audio.");
        try
        {
            using var dst = File.Create(path);
            src.CopyTo(dst);
        }
        catch (IOException)
        {
            // Update while the audio engine has the old version loaded: a loaded DLL can be renamed.
            var old = path + $".{DateTime.Now:yyyyMMddHHmmss}.old";
            File.Move(path, old);
            MoveFileEx(old, null, 4 /* MOVEFILE_DELAY_UNTIL_REBOOT */);
            src.Position = 0;
            using var dst = File.Create(path);
            src.CopyTo(dst);
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool MoveFileEx(string existing, string? newName, int flags);

    /// <summary>The app (any user) writes the effect settings file here; the effect reads it.</summary>
    private static void CreateDataDir()
    {
        var dir = Directory.CreateDirectory(DataDir);
        var sec = dir.GetAccessControl();
        sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
            FileSystemRights.Modify, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
        // The audio engine runs as LOCAL SERVICE and writes its diagnostic log here.
        sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null),
            FileSystemRights.Modify, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
        dir.SetAccessControl(sec);
    }

    private static void WriteUninstallEntry()
    {
        using var k = Registry.LocalMachine.CreateSubKey(UninstallKey);
        k.SetValue("DisplayName", "SoundComfort");
        k.SetValue("DisplayVersion", Version);
        k.SetValue("Publisher", "icscodesings");
        k.SetValue("DisplayIcon", InstalledExe);
        k.SetValue("InstallLocation", InstallDir);
        k.SetValue("UninstallString", $"\"{InstalledExe}\" {UninstallSwitch}");
        k.SetValue("NoModify", 1, RegistryValueKind.DWord);
        k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        k.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
    }

    private static string ShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "SoundComfort.lnk");

    private static void CreateShortcut()
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return;
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic lnk = shell.CreateShortcut(ShortcutPath);
            lnk.TargetPath = InstalledExe;
            lnk.WorkingDirectory = InstallDir;
            lnk.IconLocation = InstalledExe + ",0";
            lnk.Description = "Volumen cómodo y diálogos claros";
            lnk.Save();
        }
        catch (Exception e) { Log.Write("Acceso directo: " + e.Message); }
    }

    private static void RunHidden(string file, string args, bool throwOnError, bool wait = true)
    {
        var psi = new ProcessStartInfo(file, args) { CreateNoWindow = true, UseShellExecute = false };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"No se pudo ejecutar {file}");
        if (!wait) return;
        p.WaitForExit(60000);
        if (throwOnError && p.ExitCode != 0) throw new InvalidOperationException($"{file} terminó con el código {p.ExitCode}");
    }

    // ---- user part --------------------------------------------------------------------------

    /// <summary>Runs this same executable as administrator with one switch and waits for it.</summary>
    public static async Task<Elevation.Result> RunElevatedAsync(string elevatedSwitch)
    {
        var resultFile = Path.Combine(Path.GetTempPath(), $"soundcomfort-{Guid.NewGuid():N}.txt");
        var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
        psi.ArgumentList.Add(elevatedSwitch);
        psi.ArgumentList.Add("--result");
        psi.ArgumentList.Add(resultFile);
        try
        {
            using var p = Process.Start(psi);
            if (p is null) return new(false, "No se pudo iniciar.");
            await p.WaitForExitAsync();
            var msg = File.Exists(resultFile) ? await File.ReadAllTextAsync(resultFile) : "";
            return new(p.ExitCode == 0, msg);
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            return new(false, "Has cancelado el permiso de administrador. No se ha cambiado nada.");
        }
        finally
        {
            try { File.Delete(resultFile); } catch (IOException) { }
        }
    }

    /// <summary>"--uninstall" from Windows Settings > Apps: confirm, clean the user part, elevate.</summary>
    public static int Uninstall()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var answer = MessageBox.Show(
            "¿Quieres desinstalar SoundComfort?\n\nTus altavoces y auriculares volverán a estar exactamente como antes.",
            "Desinstalar SoundComfort", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return 0;
        Autostart.Apply(false);
        try { Directory.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SoundComfort"), true); }
        catch (Exception) { }
        var result = RunElevatedAsync(UninstallElevatedSwitch).GetAwaiter().GetResult();
        MessageBox.Show(result.Message, "SoundComfort", MessageBoxButton.OK,
                        result.Ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        app.Shutdown();
        return result.Ok ? 0 : 1;
    }
}

/// <summary>One-screen installer shown when the program runs from outside Program Files.</summary>
internal sealed class SetupWindow : Window
{
    private readonly TextBlock _status = Theme.Label("", 12, Theme.TextMuted);
    private readonly ActionButton _install;
    private readonly ToggleSwitch _autostart = new("Iniciar con Windows", 40, 22) { IsOn = true };

    public bool Installed { get; private set; }
    public bool StartWithWindows => _autostart.IsOn;

    public SetupWindow()
    {
        Title = "Instalar SoundComfort";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Theme.Background;
        FontFamily = Theme.Font;
        UseLayoutRounding = true;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 40, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(0, 0, 0, 1) });

        bool update = Setup.IsInstalled;
        _install = new ActionButton(update ? "Actualizar" : "Instalar", ButtonKind.Primary) { MinWidth = 140 };
        _install.Click += async () => await InstallAsync();
        var cancel = new ActionButton("Cancelar", ButtonKind.Ghost) { Margin = new Thickness(0, 0, 10, 0) };
        cancel.Click += Close;

        var close = new ActionButton("", ButtonKind.Ghost, Theme.IconClose) { Width = 40, Height = 32, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += Close;
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);

        var logo = new Image { Width = 56, Height = 56, Source = MainWindow.LoadLogo(), HorizontalAlignment = HorizontalAlignment.Left };
        var buttons = Theme.Row(cancel, _install);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Margin = new Thickness(0, 24, 0, 0);

        _autostart.VerticalAlignment = VerticalAlignment.Center;
        var option = Theme.Row(_autostart, Theme.Label("Iniciar con Windows", 13, Theme.Text).With(t => { t.Margin = new Thickness(12, 0, 0, 0); t.VerticalAlignment = VerticalAlignment.Center; }));
        option.Margin = new Thickness(0, 18, 0, 0);

        Content = Theme.Column(
            close,
            Theme.Column(
                logo.With(l => l.Margin = new Thickness(0, 0, 0, 16)),
                Theme.Label(update ? "Actualizar SoundComfort" : "Instalar SoundComfort", 24, Theme.Text, FontWeights.SemiBold),
                Theme.Label("Volumen cómodo y diálogos claros en todo lo que suena en tu PC.", 13, Theme.TextMuted).With(t => t.Margin = new Thickness(0, 6, 0, 18)),
                Theme.Label("Qué va a pasar:", 13, Theme.Text, FontWeights.SemiBold),
                Theme.Label("• Windows te pedirá permiso de administrador una sola vez.\n" +
                            "• Se activará en tu salida de audio actual; el sonido se cortará un segundo.\n" +
                            "• Podrás desinstalarlo desde Configuración > Aplicaciones y todo volverá a estar como antes.",
                            13, Theme.TextMuted).With(t => { t.Margin = new Thickness(0, 6, 0, 0); t.LineHeight = 22; }),
                option,
                _status.With(s => s.Margin = new Thickness(0, 14, 0, 0)),
                buttons)
            .With(p => p.Margin = new Thickness(32, 0, 32, 28)));
        if (!Setup.HasEmbeddedEffect)
        {
            _status.Text = "Este archivo no incluye el efecto de audio. Usa SoundComfort-Setup.exe de la carpeta de publicación.";
            _status.Foreground = Theme.Danger;
            _install.IsEnabled = false;
        }
    }

    private async Task InstallAsync()
    {
        _install.IsEnabled = false;
        _status.Foreground = Theme.TextMuted;
        _status.Text = "Instalando… acepta el aviso de Windows.";
        var result = await Setup.RunElevatedAsync(Setup.InstallSwitch);
        _status.Text = result.Message;
        _status.Foreground = result.Ok ? Theme.Accent : Theme.Danger;
        if (result.Ok)
        {
            Installed = true;
            await Task.Delay(1200);
            Close();
        }
        else
        {
            _install.IsEnabled = true;
        }
    }
}
