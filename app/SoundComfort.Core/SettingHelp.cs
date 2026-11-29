// SoundComfort - plain-language explanation of what each setting does at its current value.
// Copyright (c) icscodesings. All rights reserved.
namespace SoundComfort.Core;

public enum Setting { Comfort, Intensity, Compression, Dialog, Volume, PeakProtection, Ceiling }

public static class SettingHelp
{
    /// <summary>What raising and lowering the setting does, always the same.</summary>
    public static (string More, string Less) Range(Setting s) => s switch
    {
        Setting.Comfort => ("Más alto: todo suena más fuerte", "Más bajo: todo suena más suave"),
        Setting.Intensity => ("Más: corrige antes y con más fuerza", "Menos: cambios más lentos y naturales"),
        Setting.Compression => ("Más: susurros y explosiones más parecidos", "Menos: conserva la dinámica original"),
        Setting.Dialog => ("Más: voces más presentes", "Menos: sonido más neutro"),
        Setting.Volume => ("Más: más volumen final", "Menos: más margen sin tocar Windows"),
        Setting.PeakProtection => ("Activada: ningún golpe supera el techo", "Desactivada: los picos pasan tal cual"),
        Setting.Ceiling => ("Más alto: picos con más pegada", "Más bajo: picos más suaves, más seguro"),
        _ => ("", ""),
    };

    /// <summary>What the current value means for what you hear.</summary>
    public static string Now(Setting s, float value) => s switch
    {
        Setting.Comfort => value switch
        {
            < 3.5f => "Ahora: muy bajo, ideal de noche o con gente durmiendo.",
            < 5.5f => "Ahora: suave, para escuchar sin molestar.",
            < 7.5f => "Ahora: nivel de salón, cómodo para series y películas.",
            _ => "Ahora: alto, para ambientes ruidosos o altavoces pequeños.",
        },
        Setting.Intensity => value switch
        {
            < 0.25f => "Ahora: apenas actúa; notarás los cambios de volumen de la fuente.",
            < 0.6f => "Ahora: corrige con calma, casi imperceptible.",
            < 0.85f => "Ahora: mantiene el volumen estable sin que se note el ajuste.",
            _ => "Ahora: máximo control; en música puede sonar algo plano.",
        },
        Setting.Compression => value switch
        {
            < 0.2f => "Ahora: dinámica casi intacta; las explosiones siguen siendo fuertes.",
            < 0.5f => "Ahora: suaviza los extremos manteniendo la emoción.",
            < 0.8f => "Ahora: diálogos y acción a niveles cercanos.",
            _ => "Ahora: todo muy igualado; perfecto a volumen bajo, menos impacto.",
        },
        Setting.Dialog => value switch
        {
            < 0.1f => "Ahora: no realza la voz.",
            < 0.5f => "Ahora: ligero realce cuando hay diálogo.",
            < 0.8f => "Ahora: voces claras por encima de música y efectos.",
            _ => "Ahora: voz al máximo; la música de fondo queda algo más atrás.",
        },
        Setting.Volume => value switch
        {
            < 1f => "Ahora: silencio.",
            < 50f => "Ahora: reduce bastante el volumen tras el procesado.",
            < 95f => "Ahora: reduce un poco el volumen tras el procesado.",
            _ => "Ahora: sin reducción; usa el volumen de Windows como siempre.",
        },
        Setting.PeakProtection => value >= 0.5f
            ? "Ahora: protege tus oídos y altavoces de golpes repentinos."
            : "Ahora: sin red de seguridad; un pico puede sonar fuerte o distorsionar.",
        Setting.Ceiling => value switch
        {
            <= -4f => "Ahora: techo muy prudente, ideal de noche.",
            <= -2f => "Ahora: techo moderado con buen margen.",
            _ => "Ahora: techo estándar, máxima pegada sin distorsión.",
        },
        _ => "",
    };

    /// <summary>Two-line text shown under a control.</summary>
    public static string Full(Setting s, float value)
    {
        var (more, less) = Range(s);
        return $"{Now(s, value)}\n{more} · {less}";
    }
}
