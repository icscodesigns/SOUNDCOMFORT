// SoundComfort - everything the main window does, without any UI code, so it can be tested.
// Copyright (c) icscodesings. All rights reserved.
namespace SoundComfort.Core;

/// <summary>One refresh of the meters for the UI (10 times per second).</summary>
public sealed record MeterSnapshot(
    EffectState State,
    SharedMeters Meters,
    StatusText.Status Status,
    float TotalGainDb,
    bool VoiceDetected);

public sealed class ControlModel
{
    public const int HistoryLength = 300;  // 30 s at 10 refreshes per second

    private readonly IEffectConnection _effect;
    private readonly SettingsStore? _store;
    private AppConfig _config;
    private bool _dirty;
    private DateTime _lastChange;

    public ControlModel(IEffectConnection effect, SettingsStore? store, AppConfig? config = null)
    {
        _effect = effect;
        _store = store;
        _config = config ?? store?.Load() ?? new AppConfig();
        _config = _config with { Current = _config.Current.Clamped() with { BypassGainDb = 0 } };
        Push();
    }

    public event Action? SettingsChanged;

    /// <summary>Time source (replaceable in tests).</summary>
    public Func<DateTime> Clock { get; set; } = () => DateTime.Now;

    public AppConfig Config => _config;
    public AudioSettings Settings => _config.Current;

    /// <summary>True while the user holds "Escuchar original".</summary>
    public bool ComparingOriginal { get; private set; }

    public float ComfortLevel => Scales.LufsToComfort(Settings.TargetLufs);
    public float VolumePercent => Scales.DbToVolumePercent(Settings.OutputGainDb);

    public float[] InputHistory { get; } = Fill(new float[HistoryLength], -70f);
    public float[] OutputHistory { get; } = Fill(new float[HistoryLength], -70f);
    public int HistoryHead { get; private set; }

    /// <summary>Loudness, applied gain and voice at 30 s / 5 min / 30 min, for the charts.</summary>
    public MeterHistory History { get; } = new();

    private static float[] Fill(float[] a, float v) { Array.Fill(a, v); return a; }

    // ---- volume log -------------------------------------------------------------------------

    /// <summary>The running volume log, or null.</summary>
    public VolumeRecorder? Recorder { get; private set; }
    public event Action? RecordingChanged;

    public void StartRecording(VolumeRecorder recorder)
    {
        StopRecording();
        Recorder = recorder;
        RecordingChanged?.Invoke();
    }

    public void StopRecording()
    {
        if (Recorder is null) return;
        Recorder.Dispose();
        Recorder = null;
        RecordingChanged?.Invoke();
    }

    /// <summary>"alto" or "bajo": the user felt this moment was too loud or too quiet.</summary>
    public void MarkRecording(string label) => Recorder?.Mark(label);

    // ---- user actions -----------------------------------------------------------------------

    public void SetEnabled(bool on) => Change(Settings with { Enabled = on }, keepProfile: true);

    public void SelectProfile(ProfileId id) =>
        Change(Profiles.Apply(Settings, id, _config.Custom), keepProfile: true);

    public void SetComfortLevel(float level) =>
        Change(Settings with { TargetLufs = Scales.ComfortToLufs(MathF.Round(level * 2) / 2) });

    public void SetIntensity(float v) => Change(Settings with { Intensity = v });
    public void SetCompression(float v) => Change(Settings with { Compression = v });
    public void SetDialog(float v) => Change(Settings with { Dialog = v });
    public void SetPeakProtection(bool on) => Change(Settings with { PeakProtection = on });
    public void SetCeiling(float db) => Change(Settings with { CeilingDb = db });
    public void SetMaxBoost(float db) => Change(Settings with { MaxBoostDb = MathF.Round(db) });
    public void SetRiseSpeed(float v) => Change(Settings with { RiseSpeed = v });

    /// <summary>Output volume is not part of a profile, so changing it keeps the profile.</summary>
    public void SetVolumePercent(float percent) =>
        Change(Settings with { OutputGainDb = Scales.VolumePercentToDb(percent) }, keepProfile: true);

    public void ToggleEnabled() => SetEnabled(!Settings.Enabled);

    /// <summary>
    /// Starts or stops the A/B comparison: the original is played at the same loudness as the
    /// processed sound, so the difference heard is the processing and not just "louder".
    /// </summary>
    public void CompareOriginal(bool on)
    {
        if (on == ComparingOriginal) return;
        ComparingOriginal = on;
        float match = 0f;
        if (on && _effect.TryReadMeters(out var m)) match = StatusText.AbMatchGainDb(m);
        _abGainDb = match;
        Push();
        SettingsChanged?.Invoke();
    }

    private float _abGainDb;

    // ---- user presets ---------------------------------------------------------------------------

    public const int MaxPresets = 12, MaxPresetName = 30;
    public IReadOnlyList<UserPreset> UserPresets => _config.UserPresets;

    /// <summary>Cleans a name typed by the user; null when nothing usable is left.</summary>
    public static string? CleanPresetName(string? name)
    {
        var n = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (n.Length > MaxPresetName) n = n[..MaxPresetName].TrimEnd();
        return n.Length == 0 ? null : n;
    }

    /// <summary>
    /// Saves the current settings under a name (replacing a preset with the same name) and makes
    /// it the active one. Returns false for an empty name or when the list is full.
    /// </summary>
    public bool SavePreset(string name)
    {
        var n = CleanPresetName(name);
        if (n is null) return false;
        var list = _config.UserPresets.ToList();
        int i = list.FindIndex(p => string.Equals(p.Name, n, StringComparison.CurrentCultureIgnoreCase));
        if (i < 0 && list.Count >= MaxPresets) return false;
        var saved = Settings with { Profile = ProfileId.Custom, PresetName = n, BypassGainDb = 0 };
        var preset = new UserPreset(n, saved with { Enabled = true });
        if (i >= 0) list[i] = preset; else list.Add(preset);
        _config = _config with { UserPresets = list, Current = saved, Custom = saved };
        Push();
        MarkDirty();
        SettingsChanged?.Invoke();
        return true;
    }

    public void ApplyPreset(string name)
    {
        var p = _config.UserPresets.FirstOrDefault(x => x.Name == name);
        if (p is null) return;
        var next = p.Settings.Clamped() with
        {
            Enabled = Settings.Enabled,
            OutputGainDb = Settings.OutputGainDb,
            BypassGainDb = 0,
            Profile = ProfileId.Custom,
            PresetName = p.Name,
        };
        _config = _config with { Current = next, Custom = next };
        Push();
        MarkDirty();
        SettingsChanged?.Invoke();
    }

    public void DeletePreset(string name)
    {
        var list = _config.UserPresets.Where(p => p.Name != name).ToList();
        if (list.Count == _config.UserPresets.Count) return;
        var current = Settings.PresetName == name ? Settings with { PresetName = null } : Settings;
        _config = _config with { UserPresets = list, Current = current };
        MarkDirty();
        SettingsChanged?.Invoke();
    }

    public void SetOptions(bool startWithWindows, bool startMinimized)
    {
        _config = _config with { StartWithWindows = startWithWindows, StartMinimized = startMinimized };
        MarkDirty();
    }

    public void CompleteFirstRun()
    {
        _config = _config with { FirstRunCompleted = true };
        MarkDirty();
        Flush(force: true);
    }

    /// <summary>Changing a profile value turns the profile into "Personalizado" and remembers it.</summary>
    private void Change(AudioSettings next, bool keepProfile = false)
    {
        next = next.Clamped();
        if (!keepProfile && (next.Profile != ProfileId.Custom || next.PresetName is not null))
            next = next with { Profile = ProfileId.Custom, PresetName = null };
        var custom = next.Profile == ProfileId.Custom ? next : _config.Custom;
        if (next == Settings && custom == _config.Custom) return;
        _config = _config with { Current = next, Custom = custom };
        Push();
        MarkDirty();
        SettingsChanged?.Invoke();
    }

    private void MarkDirty()
    {
        _dirty = true;
        _lastChange = DateTime.UtcNow;
    }

    /// <summary>What is sent to the effect right now (A/B overrides the on/off state).</summary>
    public AudioSettings EffectiveSettings =>
        ComparingOriginal ? Settings with { Enabled = false, BypassGainDb = _abGainDb } : Settings;

    private void Push() => _effect.Send(EffectiveSettings);

    /// <summary>Called when the user quits from the tray: the effect lives in audiodg.exe and would keep
    /// processing with the last settings, so leave it in pass-through (without touching the saved config).</summary>
    public void ReleaseEffect()
    {
        var off = Settings with { Enabled = false, BypassGainDb = 0 };
        _effect.Send(off);
        _store?.TrySaveEffectSettings(off);
    }

    /// <summary>Saves to disk at most every second while the user drags a control.</summary>
    public bool Flush(bool force = false)
    {
        if (!_dirty || _store is null) return false;
        if (!force && DateTime.UtcNow - _lastChange < TimeSpan.FromSeconds(1)) return false;
        _store.Save(_config);
        _dirty = false;
        return true;
    }

    // ---- meters -----------------------------------------------------------------------------

    public MeterSnapshot Refresh()
    {
        var state = _effect.State;
        SharedMeters m = default;
        if (state != EffectState.Waiting && !_effect.TryReadMeters(out m)) m = default;
        if (state == EffectState.Waiting) m = default;

        bool live = state == EffectState.Active;
        InputHistory[HistoryHead] = live ? Math.Max(-70f, m.InputShortTermLufs) : -70f;
        OutputHistory[HistoryHead] = live ? Math.Max(-70f, m.OutputShortTermLufs) : -70f;
        HistoryHead = (HistoryHead + 1) % HistoryLength;

        float total = live && Settings.Enabled && !ComparingOriginal
            ? m.OutputShortTermLufs - m.InputShortTermLufs
            : 0f;
        if (!float.IsFinite(total) || m.InputShortTermLufs < -60f) total = 0f;
        bool sound = live && m.InputShortTermLufs > -60f;
        History.Add(sound ? m.InputShortTermLufs : float.NaN, sound ? m.OutputShortTermLufs : float.NaN,
                    sound ? total : float.NaN, sound ? m.VoiceProbability * 100f : float.NaN);
        if (Recorder is { } rec)
        {
            var now = Clock();
            rec.Sample(now, state, m, Settings);
            if (rec.Expired(now)) StopRecording();
        }
        var status = StatusText.Describe(state, m, ComparingOriginal ? Settings with { Enabled = false, BypassGainDb = _abGainDb == 0 ? 0.001f : _abGainDb } : Settings);
        return new MeterSnapshot(state, m, status, total, live && m.VoiceProbability > 0.6f);
    }
}
