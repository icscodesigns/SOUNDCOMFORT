// SoundComfort - persistent configuration.
// Copyright (c) icscodesings. All rights reserved.
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundComfort.Core;

public sealed record AppConfig
{
    public AudioSettings Current { get; init; } = Profiles.Get(ProfileId.CinemaBalanced);
    public AudioSettings? Custom { get; init; }
    public bool StartWithWindows { get; init; } = true;
    public bool StartMinimized { get; init; } = true;
    public string Hotkey { get; init; } = "Ctrl+Alt+S";
    public bool FirstRunCompleted { get; init; }
    /// <summary>Profiles the user saved with their own name.</summary>
    public IReadOnlyList<UserPreset> UserPresets { get; init; } = Array.Empty<UserPreset>();
}

/// <summary>A named set of settings saved by the user.</summary>
public sealed record UserPreset(string Name, AudioSettings Settings);

/// <summary>
/// Saves the app configuration (JSON, per user) and the effect settings file
/// (%ProgramData%\SoundComfort\settings.bin) that the effect reads when the app is closed.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _configPath;
    private readonly string _effectSettingsPath;

    public SettingsStore(string userDataDir, string machineDataDir)
    {
        _configPath = Path.Combine(userDataDir, "config.json");
        _effectSettingsPath = Path.Combine(machineDataDir, "settings.bin");
    }

    public static SettingsStore ForCurrentUser() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SoundComfort"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SoundComfort"));

    public string ConfigPath => _configPath;
    public string EffectSettingsPath => _effectSettingsPath;

    public AppConfig Load()
    {
        try
        {
            if (File.Exists(_configPath))
            {
                var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(_configPath), Json);
                if (cfg is not null) return cfg with { Current = cfg.Current.Clamped() with { BypassGainDb = 0 } };
            }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // A damaged file must never stop the app: start from defaults.
        }
        return new AppConfig();
    }

    public void Save(AppConfig config)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_configPath)!);
        var tmp = _configPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(config, Json));
        File.Move(tmp, _configPath, overwrite: true);
        TrySaveEffectSettings(config.Current with { BypassGainDb = 0 });
    }

    /// <summary>Best effort: the folder is created writable for users by the installer.</summary>
    public bool TrySaveEffectSettings(AudioSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_effectSettingsPath)!);
            File.WriteAllBytes(_effectSettingsPath, SharedSettings.From(settings).ToBytes());
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
