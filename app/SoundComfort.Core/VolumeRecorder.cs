// SoundComfort - volume log: what came in, what went out and what the user felt, for tuning presets.
// Copyright (c) icscodesings. All rights reserved.
using System.Globalization;
using System.Text;

namespace SoundComfort.Core;

/// <summary>
/// Writes one CSV row every <see cref="Interval"/> with the meters and the settings in use,
/// plus the user's marks ("muy alto" / "muy bajo") on the row where they pressed them.
/// </summary>
public sealed class VolumeRecorder : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(200);
    public static readonly TimeSpan MaxDuration = TimeSpan.FromHours(4);

    public const string Header =
        "tiempo_s,hora,estado,procesado,perfil,nivel_lufs,intensidad,compresion,dialogos,techo_volumen,subida_max_db,rapidez," +
        "entrada_400ms,entrada_3s,salida_400ms,salida_3s,nivelador_db,compresor_db,subida_db,limitador_db," +
        "dialogo_db,voz,pico_entrada_db,pico_salida_db,marca";

    private readonly TextWriter _writer;
    private readonly DateTime _start;
    private DateTime _nextRow;
    private DateTime _lastFlush;
    private string _pendingMark = "";

    public VolumeRecorder(TextWriter writer, DateTime now, string? path = null)
    {
        _writer = writer;
        _start = now;
        _nextRow = now;
        _lastFlush = now;
        Path = path;
        _writer.WriteLine("# SoundComfort - registro de volumen");
        _writer.WriteLine($"# inicio {now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}; LUFS = sonoridad (−20 = nivel 6); marcas: alto, bajo");
        _writer.WriteLine(Header);
    }

    /// <summary>Creates the CSV in <paramref name="folder"/> named after the start time.</summary>
    public static VolumeRecorder Create(string folder, DateTime now)
    {
        Directory.CreateDirectory(folder);
        var path = System.IO.Path.Combine(folder, $"registro-{now:yyyyMMdd-HHmmss}.csv");
        var writer = new StreamWriter(path, false, new UTF8Encoding(false));
        return new VolumeRecorder(writer, now, path);
    }

    public string? Path { get; }
    public int Rows { get; private set; }
    public int Marks { get; private set; }
    public TimeSpan Elapsed(DateTime now) => now - _start;
    public bool Expired(DateTime now) => now - _start >= MaxDuration;

    /// <summary>Marks the current moment; written on the next row.</summary>
    public void Mark(string label)
    {
        _pendingMark = _pendingMark.Length == 0 ? label : _pendingMark + "+" + label;
        Marks++;
    }

    public void Sample(DateTime now, EffectState state, in SharedMeters m, AudioSettings s)
    {
        if (now < _nextRow && _pendingMark.Length == 0) return;
        _nextRow = now + Interval;
        var c = CultureInfo.InvariantCulture;
        string F(float v) => float.IsFinite(v) ? Math.Max(-120f, v).ToString("0.0", c) : "";
        var line = string.Join(',',
            (now - _start).TotalSeconds.ToString("0.0", c),
            now.ToString("HH:mm:ss.f", c),
            state switch { EffectState.Active => "sonando", EffectState.Idle => "silencio", _ => "esperando" },
            s.Enabled ? "1" : "0",
            s.Profile.ToString(),
            F(s.TargetLufs), F(s.Intensity), F(s.Compression), F(s.Dialog), s.CapMode ? "1" : "0", F(s.MaxBoostDb), F(s.RiseSpeed),
            F(m.InputMomentaryLufs), F(m.InputShortTermLufs), F(m.OutputMomentaryLufs), F(m.OutputShortTermLufs),
            F(m.LevelerGainDb), F(m.CompressorGainDb), F(m.UpwardGainDb), F(m.LimiterGainDb),
            F(m.DialogBoostDb), F(m.VoiceProbability * 100f), F(m.InputPeakDb), F(m.OutputPeakDb),
            _pendingMark);
        _writer.WriteLine(line);
        _pendingMark = "";
        Rows++;
        if (now - _lastFlush >= TimeSpan.FromSeconds(2))
        {
            _writer.Flush();
            _lastFlush = now;
        }
    }

    public void Dispose()
    {
        _writer.Flush();
        _writer.Dispose();
    }
}
