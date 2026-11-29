// SoundComfort - the administrator commands run by the installer and by "Dispositivos".
// The app starts itself elevated with "--registrar <command>" so the user sees a single prompt.
// Copyright (c) icscodesings. All rights reserved.
namespace SoundComfort.Core.Registration;

public interface IAudioServiceControl
{
    /// <summary>Restarts the Windows Audio service so the devices load the new effect list.</summary>
    void Restart();
}

public static class RegistrarCommand
{
    public const string Switch = "--registrar";

    public const int Ok = 0, BadArguments = 2, Failed = 3;

    public static string Usage =>
        "SoundComfort.exe --registrar install-default | install <id> [auto|alternativo] | uninstall <id> | uninstall-all | repair";

    /// <summary>Runs one command. Returns the process exit code; <paramref name="message"/> explains it.</summary>
    public static int Run(IReadOnlyList<string> args, IRegistryAccess registry, IAudioServiceControl audio, out string message)
    {
        var r = new EffectRegistrar(registry);
        try
        {
            if (args.Count == 0) { message = Usage; return BadArguments; }
            bool changed;
            switch (args[0].ToLowerInvariant())
            {
                case "install-default":
                {
                    var target = r.Endpoints().FirstOrDefault(e => e.IsDefault) ?? r.Endpoints().FirstOrDefault(e => e.Active);
                    if (target is null) { message = "No se ha encontrado ninguna salida de audio activa."; return Failed; }
                    r.Install(target.Id, ParseMode(args, 1));
                    message = $"Activado en {target.DisplayName}.";
                    changed = true;
                    break;
                }
                case "install":
                    if (args.Count < 2) { message = Usage; return BadArguments; }
                    r.Install(args[1], ParseMode(args, 2));
                    message = "Activado.";
                    changed = true;
                    break;
                case "uninstall":
                    if (args.Count < 2) { message = Usage; return BadArguments; }
                    r.Uninstall(args[1]);
                    message = "Desactivado y dispositivo restaurado.";
                    changed = true;
                    break;
                case "uninstall-all":
                    r.UninstallAll();
                    message = "SoundComfort se ha quitado de todos los dispositivos.";
                    changed = true;
                    break;
                case "repair":
                    var repaired = r.Repair();
                    changed = repaired.Count > 0;
                    message = changed ? $"Reparado en {repaired.Count} dispositivo(s)." : "No había nada que reparar.";
                    break;
                default:
                    message = Usage;
                    return BadArguments;
            }
            if (changed) audio.Restart();
            return Ok;
        }
        catch (ArgumentException e) { message = e.Message; return BadArguments; }
        catch (Exception e) { message = "Error: " + e.Message; return Failed; }
    }

    private static InstallMode ParseMode(IReadOnlyList<string> args, int index) =>
        args.Count > index && args[index].StartsWith("alt", StringComparison.OrdinalIgnoreCase)
            ? InstallMode.Alternative
            : InstallMode.Auto;
}
