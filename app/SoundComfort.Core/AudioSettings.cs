// SoundComfort - user settings and built-in profiles.
// Copyright (c) icscodesings. All rights reserved.
namespace SoundComfort.Core;

public enum ProfileId
{
    CinemaBalanced = 0,
    ClearDialogue = 1,
    NightLowVolume = 2,
    Music = 3,
    Custom = 4,
    VolumeCap = 5,
}

/// <summary>Processing settings sent to the audio effect. Mirrors sc::Params in the C++ engine.</summary>
public sealed record AudioSettings
{
    public bool Enabled { get; init; } = true;
    public float TargetLufs { get; init; } = -20f;
    public float Intensity { get; init; } = 0.7f;
    public float Compression { get; init; } = 0.5f;
    public float Dialog { get; init; } = 0.5f;
    public bool PeakProtection { get; init; } = true;
    public float CeilingDb { get; init; } = -1f;
    public float OutputGainDb { get; init; } = 0f;
    public float BypassGainDb { get; init; } = 0f;
    public ProfileId Profile { get; init; } = ProfileId.CinemaBalanced;
    /// <summary>Volume cap: the comfort level is a ceiling that loud sounds may not exceed.</summary>
    public bool CapMode { get; init; }
    /// <summary>Most the leveler may raise quiet passages and dialogue (dB).</summary>
    public float MaxBoostDb { get; init; } = 28f;
    /// <summary>0..1: how fast quiet passages and dialogue are brought up.</summary>
    public float RiseSpeed { get; init; } = 0.5f;
    /// <summary>Name of the user preset these settings came from, while unchanged (app only).</summary>
    public string? PresetName { get; init; }

    /// <summary>Returns a copy with every value inside the range the engine accepts.</summary>
    public AudioSettings Clamped() => this with
    {
        TargetLufs = Clamp(TargetLufs, -30f, -12f, -20f),
        Intensity = Clamp(Intensity, 0f, 1f, 0.7f),
        Compression = Clamp(Compression, 0f, 1f, 0.5f),
        Dialog = Clamp(Dialog, 0f, 1f, 0.5f),
        CeilingDb = Clamp(CeilingDb, -6f, -1f, -1f),
        OutputGainDb = Clamp(OutputGainDb, -60f, 6f, 0f),
        BypassGainDb = Clamp(BypassGainDb, -24f, 24f, 0f),
        MaxBoostDb = Clamp(MaxBoostDb, 0f, 32f, 28f),
        RiseSpeed = Clamp(RiseSpeed, 0f, 1f, 0.5f),
    };

    private static float Clamp(float v, float lo, float hi, float fallback) =>
        float.IsFinite(v) ? Math.Clamp(v, lo, hi) : fallback;
}

public static class Profiles
{
    public sealed record ProfileInfo(ProfileId Id, string Name, string Description, string Icon);

    public static ProfileInfo Info(ProfileId id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];

    public static IReadOnlyList<ProfileInfo> All { get; } = new[]
    {
        new ProfileInfo(ProfileId.CinemaBalanced, "Cine equilibrado", "Diálogos claros y acción contenida", ""),
        new ProfileInfo(ProfileId.ClearDialogue, "Diálogos claros", "Máxima inteligibilidad de la voz", ""),
        new ProfileInfo(ProfileId.NightLowVolume, "Volumen bajo nocturno", "Compresión intensa para escuchar bajito", ""),
        new ProfileInfo(ProfileId.Music, "Música", "Respeta la dinámica, sólo iguala volúmenes", ""),
        new ProfileInfo(ProfileId.VolumeCap, "Techo de volumen", "Ningún sonido pasa de tu nivel; lo bajo conserva su tono", ""),
        new ProfileInfo(ProfileId.Custom, "Personalizado", "Tus propios ajustes", ""),
    };

    /// <summary>Preset values. Must match sc::profileParams() in engine/src/Engine.cpp.</summary>
    public static AudioSettings Get(ProfileId id) => id switch
    {
        ProfileId.ClearDialogue => new AudioSettings { TargetLufs = -20, Intensity = 0.8f, Compression = 0.45f, Dialog = 0.9f, CeilingDb = -1, MaxBoostDb = 29, RiseSpeed = 0.6f, Profile = id },
        ProfileId.NightLowVolume => new AudioSettings { TargetLufs = -26, Intensity = 1.0f, Compression = 0.9f, Dialog = 0.7f, CeilingDb = -3, MaxBoostDb = 32, Profile = id },
        ProfileId.VolumeCap => new AudioSettings { TargetLufs = -20, Intensity = 0.4f, Compression = 0.6f, Dialog = 0.5f, CeilingDb = -1, CapMode = true, MaxBoostDb = 6, Profile = id },
        ProfileId.Music => new AudioSettings { TargetLufs = -18, Intensity = 0.4f, Compression = 0.1f, Dialog = 0.0f, CeilingDb = -1, MaxBoostDb = 24, RiseSpeed = 0.4f, Profile = id },
        _ => new AudioSettings { TargetLufs = -20, Intensity = 0.7f, Compression = 0.5f, Dialog = 0.5f, CeilingDb = -1, Profile = id },
    };

    /// <summary>Applies a preset while keeping the user's on/off state and output volume.</summary>
    public static AudioSettings Apply(AudioSettings current, ProfileId id, AudioSettings? custom = null)
    {
        var preset = id == ProfileId.Custom && custom is not null ? custom : Get(id);
        return preset with
        {
            Enabled = current.Enabled,
            OutputGainDb = current.OutputGainDb,
            BypassGainDb = 0,
            Profile = id,
            PresetName = null,
        };
    }
}
