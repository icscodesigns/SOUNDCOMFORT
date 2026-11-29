// SoundComfort - plain-language explanation of what each setting does at its current value.
// Copyright (c) icscodesings. All rights reserved.
namespace SoundComfort.Core;

public enum Setting { Comfort, Intensity, Compression, Dialog, Volume, PeakProtection, Ceiling, MaxBoost, RiseSpeed }

public static class SettingHelp
{
    /// <summary>
    /// What you get by moving the control one way or the other, in everyday words.
    /// For the switch, "More" is switched on and "Less" switched off.
    /// </summary>
    public static (string More, string Less) Range(Setting s) => s switch
    {
        Setting.Comfort => ("Si lo subes: todo se oye más fuerte, útil con ruido alrededor o altavoces pequeños",
                            "Si lo bajas: todo se oye más suave, para ver algo de noche sin molestar"),
        Setting.Intensity => ("Si lo subes: el volumen se mantiene igual entre escenas y no tendrás que tocar el mando",
                              "Si lo bajas: se respetan más las subidas y bajadas de la película, suena más natural"),
        Setting.Compression => ("Si lo subes: las explosiones no te sobresaltan y los susurros se entienden, ideal a volumen bajo",
                                "Si lo bajas: los golpes y la música conservan toda su fuerza, como en el cine"),
        Setting.Dialog => ("Si lo subes: las voces se entienden mejor por encima de la música y los efectos",
                           "Si lo bajas: las voces quedan como en el original, mejor para escuchar música"),
        Setting.MaxBoost => ("Si lo subes: los diálogos y escenas muy flojas se suben hasta tu nivel aunque vengan muy bajos",
                             "Si lo bajas: las voces ya no se suben de más; lo que viene flojo se queda algo más flojo"),
        Setting.RiseSpeed => ("Si lo subes: tras una escena fuerte, los diálogos se recuperan enseguida",
                              "Si lo bajas: las subidas son lentas y suaves, sin bombeos entre frase y frase"),
        Setting.Volume => ("Si lo subes: más volumen final",
                           "Si lo bajas: bajas el volumen sin tocar el de Windows"),
        Setting.PeakProtection => ("Activada: ningún golpe repentino te sobresalta ni hace crujir los altavoces",
                                   "Desactivada: los golpes suenan tal como vienen"),
        Setting.Ceiling => ("Si lo subes: los golpes fuertes conservan más impacto",
                            "Si lo bajas: los golpes fuertes suenan más contenidos, más seguro para oídos y altavoces"),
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
        Setting.MaxBoost => value switch
        {
            < 6f => "Ahora: casi no sube nada; sólo baja lo que está fuerte.",
            < 15f => "Ahora: sube con moderación las partes flojas.",
            < 24f => "Ahora: sube bastante las voces y escenas flojas.",
            _ => "Ahora: sube todo lo necesario, incluso susurros muy bajos.",
        },
        Setting.RiseSpeed => value switch
        {
            < 0.25f => "Ahora: sube muy despacio, varios segundos.",
            < 0.6f => "Ahora: sube en uno o dos segundos.",
            < 0.85f => "Ahora: sube rápido; reconoce antes las voces.",
            _ => "Ahora: casi inmediato; puede notarse algún bombeo.",
        },
        Setting.Volume => value switch
        {
            < 1f => "Ahora: silencio.",
            < 50f => "Ahora: baja bastante el volumen final.",
            < 95f => "Ahora: baja un poco el volumen final.",
            _ => "Ahora: sin reducción; manda el volumen de Windows.",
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

    /// <summary>Text shown under a control: what each direction achieves, then where it is now.</summary>
    public static string Full(Setting s, float value)
    {
        var (more, less) = Range(s);
        return $"{more}.\n{less}.\n{Now(s, value)}";
    }
}
