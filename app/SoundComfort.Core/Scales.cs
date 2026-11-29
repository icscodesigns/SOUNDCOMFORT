// SoundComfort - conversions between friendly scales and technical values.
// Copyright (c) icscodesings. All rights reserved.
namespace SoundComfort.Core;

public static class Scales
{
    public const float MinComfort = 1f, MaxComfort = 10f;

    /// <summary>Comfort level 1..10 to LUFS: 1 = -30 LUFS, 6 = -20 LUFS, 10 = -12 LUFS.</summary>
    public static float ComfortToLufs(float level) =>
        -30f + (Math.Clamp(level, MinComfort, MaxComfort) - 1f) * 2f;

    public static float LufsToComfort(float lufs) => Math.Clamp((lufs + 30f) / 2f + 1f, MinComfort, MaxComfort);

    public static string ComfortWord(float level) => level switch
    {
        < 3.5f => "Bajo",
        < 7.5f => "Medio",
        _ => "Alto",
    };

    /// <summary>Output volume 0..100 % to dB (audio taper): 100 % = 0 dB, 50 % = -12 dB, 0 % = silence.</summary>
    public static float VolumePercentToDb(float percent)
    {
        if (percent <= 0.5f) return -60f;
        return Math.Max(-60f, 40f * MathF.Log10(Math.Min(percent, 100f) / 100f));
    }

    public static float DbToVolumePercent(float db) =>
        db <= -59.9f ? 0f : Math.Clamp(100f * MathF.Pow(10f, db / 40f), 0f, 100f);

    public static string CompressionWord(float compression) => compression switch
    {
        < 0.34f => "Natural",
        < 0.67f => "Moderada",
        _ => "Intensa",
    };

    public static string Percent(float v) => $"{Math.Round(v * 100)}\u00A0%";

    public static string Db(float db) => db > -59.9f ? $"{(db >= 0 ? "+" : "−")}{Math.Abs(db):0.0}\u00A0dB" : "−∞\u00A0dB";

    public static string SignedDb(float db) => $"{(db >= 0 ? "+" : "−")}{Math.Abs(db):0}\u00A0dB";
}
