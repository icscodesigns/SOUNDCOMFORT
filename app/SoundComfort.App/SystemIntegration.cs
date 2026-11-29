// SoundComfort - Windows integration: start with Windows, global shortcut, administrator
// commands, the audio service and the log file.
// Copyright (c) icscodesings. All rights reserved.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Interop;
using Microsoft.Win32;
using SoundComfort.Core;
using SoundComfort.Core.Registration;

namespace SoundComfort.App;

internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "SoundComfort";

    public static void Apply(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(Name, $"\"{Environment.ProcessPath}\" --minimized");
            else key.DeleteValue(Name, false);
        }
        catch (Exception e) { Log.Write("Autostart: " + e.Message); }
    }
}

/// <summary>Registers one system-wide shortcut on a window and reports when it is pressed.</summary>
internal sealed class GlobalHotkey : IDisposable
{
    private const int WmHotkey = 0x0312;
    private readonly int Id;
    private readonly HwndSource _source;
    private readonly Action _pressed;
    private bool _registered;

    public GlobalHotkey(IntPtr hwnd, Action pressed, int id = 0x5343)
    {
        Id = id;
        _source = HwndSource.FromHwnd(hwnd);
        _pressed = pressed;
        _source.AddHook(Hook);
    }

    /// <summary>Returns false when the text is invalid or another program already uses the shortcut.</summary>
    public bool Register(string text)
    {
        Unregister();
        if (!HotkeyGesture.TryParse(text, out var g)) return false;
        _registered = RegisterHotKey(_source.Handle, Id, g.Modifiers, g.VirtualKey);
        return _registered;
    }

    public void Unregister()
    {
        if (_registered) UnregisterHotKey(_source.Handle, Id);
        _registered = false;
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == Id)
        {
            _pressed();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _source.RemoveHook(Hook);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

/// <summary>Runs "SoundComfort.exe --registrar ..." as administrator (one Windows prompt).</summary>
internal static class Elevation
{
    public sealed record Result(bool Ok, string Message);

    public static async Task<Result> RunRegistrarAsync(params string[] args)
    {
        var resultFile = Path.Combine(Path.GetTempPath(), $"soundcomfort-{Guid.NewGuid():N}.txt");
        var psi = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        psi.ArgumentList.Add(RegistrarCommand.Switch);
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add("--result");
        psi.ArgumentList.Add(resultFile);
        try
        {
            using var p = Process.Start(psi);
            if (p is null) return new(false, "No se pudo iniciar el proceso.");
            await p.WaitForExitAsync();
            string msg = File.Exists(resultFile) ? await File.ReadAllTextAsync(resultFile) : "";
            return new(p.ExitCode == 0, string.IsNullOrWhiteSpace(msg) ? (p.ExitCode == 0 ? "Hecho." : $"Error {p.ExitCode}.") : msg);
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            return new(false, "Has cancelado el permiso de administrador. No se ha cambiado nada.");
        }
        catch (Exception e)
        {
            return new(false, e.Message);
        }
        finally
        {
            try { File.Delete(resultFile); } catch (IOException) { }
        }
    }

    /// <summary>Entry point of the elevated process.</summary>
    public static int RunHere(string[] args)
    {
        string? resultFile = null;
        var list = new System.Collections.Generic.List<string>();
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--result" && i + 1 < args.Length) { resultFile = args[++i]; continue; }
            list.Add(args[i]);
        }
        int code = RegistrarCommand.Run(list, new WindowsRegistry(), new AudioService(), out var message);
        Log.Write($"registrar {string.Join(' ', list)} -> {code}: {message}");
        if (resultFile is not null)
        {
            try { File.WriteAllText(resultFile, message); } catch (Exception) { }
        }
        else
        {
            Console.WriteLine(message);
        }
        return code;
    }
}

/// <summary>Restarts the Windows Audio service (audio stops for about a second).</summary>
internal sealed class AudioService : IAudioServiceControl
{
    public void Restart()
    {
        Run("net", "stop audiosrv /y");
        Run("net", "start audiosrv");
    }

    private static void Run(string file, string args)
    {
        var psi = new ProcessStartInfo(file, args) { CreateNoWindow = true, UseShellExecute = false };
        using var p = Process.Start(psi);
        if (p is not null && !p.WaitForExit(30000)) p.Kill();
    }
}

internal static class Log
{
    private static readonly object Gate = new();

    public static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SoundComfort", "SoundComfort.log");

    public static void Write(string line)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > 512 * 1024) info.Delete();
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
            }
        }
        catch (Exception) { }
    }
}
