// SoundComfort - plain-language description of what the processing is doing.
// Copyright (c) icscodesings. All rights reserved.
namespace SoundComfort.Core;

public static class StatusText
{
    public sealed record Status(string Headline, string Detail, bool InComfortZone);

    public static Status Describe(EffectState state, in SharedMeters m, AudioSettings s)
    {
        if (state == EffectState.Waiting)
            return new("Esperando audio", "El efecto se activa en cuanto suene algo", false);
        if (state == EffectState.Idle || m.InputShortTermLufs < -60f)
            return new("En silencio", "Listo para cuando reproduzcas algo", true);
        if (!s.Enabled)
            return new(s.BypassGainDb != 0 ? "Escuchando el original" : "Procesado desactivado",
                       s.BypassGainDb != 0 ? "Al mismo volumen que el procesado (A/B)" : "El audio pasa sin cambios", false);

        float distance = MathF.Abs(m.OutputShortTermLufs - s.TargetLufs);
        bool inZone = distance <= 3f;
        string headline = inZone ? "En tu nivel" : m.OutputShortTermLufs > s.TargetLufs ? "Bajando hacia tu nivel" : "Subiendo hacia tu nivel";

        string detail;
        float totalCut = m.CompressorGainDb + m.LimiterGainDb + Math.Min(0f, m.LevelerGainDb);
        if (m.LimiterGainDb < -3f || m.CompressorGainDb < -4f)
            detail = $"Conteniendo un pico fuerte {Scales.SignedDb(totalCut)}";
        else if (m.VoiceProbability > 0.6f && m.LevelerGainDb > 1f)
            detail = $"Subiendo diálogo {Scales.SignedDb(m.LevelerGainDb + Math.Max(0f, m.DialogBoostDb))}";
        else if (m.VoiceProbability > 0.6f)
            detail = "Diálogo detectado";
        else if (m.LevelerGainDb < -1f)
            detail = $"Reduciendo volumen {Scales.SignedDb(m.LevelerGainDb)}";
        else if (m.LevelerGainDb > 1f)
            detail = $"Realzando sonidos suaves {Scales.SignedDb(m.LevelerGainDb)}";
        else
            detail = "Sin cambios necesarios";
        return new(headline, detail, inZone);
    }

    /// <summary>
    /// Gain to apply to the original in A/B mode so that both sound equally loud:
    /// the difference between processed and original short-term loudness.
    /// </summary>
    public static float AbMatchGainDb(in SharedMeters m)
    {
        if (m.InputShortTermLufs < -60f || m.OutputShortTermLufs < -60f) return 0f;
        return Math.Clamp(m.OutputShortTermLufs - m.InputShortTermLufs, -24f, 24f);
    }
}
