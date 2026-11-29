// SoundComfort - tests for the main window logic, the hotkey parser and the administrator commands.
// Copyright (c) icscodesings. All rights reserved.
using SoundComfort.Core.Registration;

namespace SoundComfort.Core.Tests;

internal sealed class FakeEffect : IEffectConnection
{
    public EffectState State { get; set; } = EffectState.Active;
    public SharedMeters Meters;
    public List<AudioSettings> Sent { get; } = new();
    public AudioSettings Last => Sent[^1];
    public bool TryReadMeters(out SharedMeters meters) { meters = Meters; return State != EffectState.Waiting; }
    public void Send(AudioSettings settings) => Sent.Add(settings);
    public void Dispose() { }
}

public class ControlModelTests
{
    private static ControlModel Model(out FakeEffect fx, AppConfig? cfg = null)
    {
        fx = new FakeEffect();
        return new ControlModel(fx, null, cfg ?? new AppConfig());
    }

    [Fact]
    public void SendsSettingsOnStart()
    {
        Model(out var fx);
        Assert.Single(fx.Sent);
        Assert.True(fx.Last.Enabled);
    }

    [Fact]
    public void ChangingAValueMakesTheProfileCustomAndRemembersIt()
    {
        var m = Model(out var fx);
        m.SetDialog(1f);
        Assert.Equal(ProfileId.Custom, m.Settings.Profile);
        Assert.Equal(1f, fx.Last.Dialog);
        m.SelectProfile(ProfileId.Music);
        Assert.Equal(0f, fx.Last.Dialog);
        m.SelectProfile(ProfileId.Custom);
        Assert.Equal(1f, fx.Last.Dialog);
    }

    [Fact]
    public void VolumeAndOnOffKeepTheProfile()
    {
        var m = Model(out var fx);
        m.SelectProfile(ProfileId.NightLowVolume);
        m.SetVolumePercent(50);
        m.SetEnabled(false);
        Assert.Equal(ProfileId.NightLowVolume, m.Settings.Profile);
        Assert.Equal(-12.04f, fx.Last.OutputGainDb, 0.05f);
        Assert.False(fx.Last.Enabled);
        Assert.Equal(-26f, fx.Last.TargetLufs);
    }

    [Fact]
    public void ComfortLevelSnapsToHalfSteps()
    {
        var m = Model(out var fx);
        m.SetComfortLevel(7.3f);
        Assert.Equal(7.5f, m.ComfortLevel, 0.001f);
        Assert.Equal(-17f, fx.Last.TargetLufs, 0.001f);
    }

    [Fact]
    public void CompareOriginalPlaysTheOriginalAtTheSameLoudness()
    {
        var m = Model(out var fx);
        fx.Meters = new SharedMeters { InputShortTermLufs = -14, OutputShortTermLufs = -20 };
        m.CompareOriginal(true);
        Assert.False(fx.Last.Enabled);
        Assert.Equal(-6f, fx.Last.BypassGainDb, 0.001f);
        Assert.True(m.Settings.Enabled);  // the user's on/off state is untouched
        Assert.Equal("Escuchando el original", m.Refresh().Status.Headline);
        m.CompareOriginal(false);
        Assert.True(fx.Last.Enabled);
        Assert.Equal(0f, fx.Last.BypassGainDb);
    }

    [Fact]
    public void ComparisonIsNeverSaved()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sc-model-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(Path.Combine(dir, "u"), Path.Combine(dir, "m"));
            var fx = new FakeEffect { Meters = new SharedMeters { InputShortTermLufs = -14, OutputShortTermLufs = -20 } };
            var m = new ControlModel(fx, store);
            m.SetIntensity(0.2f);
            m.CompareOriginal(true);
            Assert.True(m.Flush(force: true));
            var loaded = store.Load();
            Assert.True(loaded.Current.Enabled);
            Assert.Equal(0.2f, loaded.Current.Intensity, 0.001f);
            Assert.Equal(0f, loaded.Current.BypassGainDb);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void FlushWaitsWhileTheUserIsDragging()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sc-model-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(Path.Combine(dir, "u"), Path.Combine(dir, "m"));
            var m = new ControlModel(new FakeEffect(), store);
            m.SetCompression(0.9f);
            Assert.False(m.Flush());
            Assert.True(m.Flush(force: true));
            Assert.False(m.Flush(force: true));  // nothing new
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void RefreshRecordsHistoryAndGain()
    {
        var m = Model(out var fx);
        fx.Meters = new SharedMeters { InputShortTermLufs = -32, OutputShortTermLufs = -21, VoiceProbability = 0.9f, LevelerGainDb = 9 };
        var snap = m.Refresh();
        Assert.Equal(11f, snap.TotalGainDb, 0.001f);
        Assert.True(snap.VoiceDetected);
        Assert.Equal(-32f, m.InputHistory[0]);
        Assert.Equal(-21f, m.OutputHistory[0]);
        Assert.Equal(1, m.HistoryHead);
    }

    [Fact]
    public void WaitingEffectShowsNoLevels()
    {
        var m = Model(out var fx);
        fx.State = EffectState.Waiting;
        fx.Meters = new SharedMeters { InputShortTermLufs = -10 };
        var snap = m.Refresh();
        Assert.Equal(0f, snap.TotalGainDb);
        Assert.Equal(-70f, m.InputHistory[0]);
        Assert.Equal("Esperando audio", snap.Status.Headline);
    }
}

public class HotkeyTests
{
    [Theory]
    [InlineData("Ctrl+Alt+S", HotkeyGesture.Control | HotkeyGesture.Alt, 'S')]
    [InlineData("shift + win + 5", HotkeyGesture.Shift | HotkeyGesture.Win, '5')]
    [InlineData("Ctrl+F9", HotkeyGesture.Control, 0x78u)]
    public void ParsesShortcuts(string text, uint mods, uint vk)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var g));
        Assert.Equal(mods | HotkeyGesture.NoRepeat, g.Modifiers);
        Assert.Equal(vk, g.VirtualKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("S")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+A+B")]
    [InlineData("Ctrl+Espacio")]
    public void RejectsInvalidShortcuts(string text) => Assert.False(HotkeyGesture.TryParse(text, out _));
}

public class RegistrarCommandTests
{
    private sealed class FakeAudio : IAudioServiceControl
    {
        public int Restarts;
        public void Restart() => Restarts++;
    }

    private static MemoryRegistry Machine()
    {
        var r = new MemoryRegistry();
        var dev = $@"{EffectRegistrar.RenderRoot}\{{AAAA}}";
        r.Set(dev, "DeviceState", RegValue.Dword(1));
        r.Set(dev + @"\Properties", EffectRegistrar.FriendlyName, RegValue.Str("Altavoces"));
        var role = new byte[16];
        BitConverter.GetBytes((ushort)2026).CopyTo(role, 0);
        BitConverter.GetBytes((ushort)1).CopyTo(role, 2);
        BitConverter.GetBytes((ushort)1).CopyTo(role, 6);
        r.Set(dev, "Role:0", new RegValue(RegValueKind.Binary, role));
        return r;
    }

    [Fact]
    public void InstallDefaultThenUninstallAll()
    {
        var reg = Machine();
        var audio = new FakeAudio();
        Assert.Equal(RegistrarCommand.Ok, RegistrarCommand.Run(new[] { "install-default" }, reg, audio, out var msg));
        Assert.Contains("Altavoces", msg);
        Assert.Equal(EndpointStatus.Installed, new EffectRegistrar(reg).Endpoints()[0].Status);
        Assert.Equal(RegistrarCommand.Ok, RegistrarCommand.Run(new[] { "uninstall-all" }, reg, audio, out _));
        Assert.Equal(EndpointStatus.NotInstalled, new EffectRegistrar(reg).Endpoints()[0].Status);
        Assert.Equal(2, audio.Restarts);
    }

    [Fact]
    public void AlternativeModeUsesTheOtherSlot()
    {
        var reg = Machine();
        RegistrarCommand.Run(new[] { "install", "{AAAA}", "alternativo" }, reg, new FakeAudio(), out _);
        Assert.Equal(EffectRegistrar.LfxSlot, new EffectRegistrar(reg).Endpoints()[0].Slot);
    }

    [Fact]
    public void RepairWithNothingToDoDoesNotRestartAudio()
    {
        var audio = new FakeAudio();
        Assert.Equal(RegistrarCommand.Ok, RegistrarCommand.Run(new[] { "repair" }, Machine(), audio, out _));
        Assert.Equal(0, audio.Restarts);
    }

    [Theory]
    [InlineData("")]
    [InlineData("install")]
    [InlineData("formatear")]
    [InlineData("install {NOPE}")]
    public void BadArgumentsAreReported(string line) =>
        Assert.Equal(RegistrarCommand.BadArguments,
                     RegistrarCommand.Run(line.Split(' ', StringSplitOptions.RemoveEmptyEntries), Machine(), new FakeAudio(), out _));

    [Fact]
    public void NoDevicesFails() =>
        Assert.Equal(RegistrarCommand.Failed, RegistrarCommand.Run(new[] { "install-default" }, new MemoryRegistry(), new FakeAudio(), out _));
}

public class SettingHelpTests
{
    [Theory]
    [InlineData(Setting.Comfort, 2f, "noche")]
    [InlineData(Setting.Comfort, 6f, "salón")]
    [InlineData(Setting.Compression, 0.1f, "explosiones siguen")]
    [InlineData(Setting.Compression, 0.9f, "volumen bajo")]
    [InlineData(Setting.Dialog, 0f, "no realza")]
    [InlineData(Setting.Volume, 100f, "sin reducción")]
    [InlineData(Setting.PeakProtection, 0f, "sin red")]
    [InlineData(Setting.Ceiling, -1f, "estándar")]
    public void ExplainsTheCurrentValue(Setting s, float value, string expected) =>
        Assert.Contains(expected, SettingHelp.Now(s, value));

    [Fact]
    public void EverySettingExplainsBothDirections()
    {
        foreach (Setting s in Enum.GetValues<Setting>())
        {
            var (more, less) = SettingHelp.Range(s);
            Assert.False(string.IsNullOrWhiteSpace(more));
            Assert.False(string.IsNullOrWhiteSpace(less));
            Assert.Contains("\n", SettingHelp.Full(s, 0.5f));
        }
    }
}

public class VolumeRecorderTests
{
    [Fact]
    public void ArrowShortcutsForMarksParse()
    {
        Assert.True(HotkeyGesture.TryParse("Ctrl+Alt+Up", out var up));
        Assert.Equal(0x26u, up.VirtualKey);
        Assert.True(HotkeyGesture.TryParse("Ctrl+Alt+Abajo", out var down));
        Assert.Equal(0x28u, down.VirtualKey);
    }

    [Fact]
    public void WritesRowsMarksAndSettings()
    {
        var sw = new StringWriter();
        var t0 = new DateTime(2026, 11, 29, 20, 0, 0);
        var rec = new VolumeRecorder(sw, t0);
        var m = new SharedMeters { InputShortTermLufs = -31.25f, OutputShortTermLufs = -20f, VoiceProbability = 0.9f };
        var s = Profiles.Get(ProfileId.CinemaBalanced);
        rec.Sample(t0, EffectState.Active, m, s);
        rec.Sample(t0.AddMilliseconds(100), EffectState.Active, m, s);   // too soon: skipped
        rec.Mark("bajo");
        rec.Sample(t0.AddMilliseconds(150), EffectState.Active, m, s);   // a mark is written at once
        rec.Sample(t0.AddMilliseconds(400), EffectState.Active, m, s);
        rec.Dispose();
        var lines = sw.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
        Assert.Equal(VolumeRecorder.Header, lines[2]);
        var rows = lines.Skip(3).ToArray();
        Assert.Equal(3, rows.Length);
        Assert.Equal(3, rec.Rows);
        Assert.Equal(1, rec.Marks);
        var cols = VolumeRecorder.Header.Split(',').Length;
        Assert.All(rows, r => Assert.Equal(cols, r.Split(',').Length));
        Assert.EndsWith(",bajo", rows[1]);
        Assert.Contains(",-31.3,", rows[0]);   // invariant decimal point
        Assert.Contains(",CinemaBalanced,", rows[0]);
        Assert.EndsWith(",", rows[2]);
    }

    [Fact]
    public void ModelRecordsWhileRefreshingAndStops()
    {
        var fx = new FakeEffect();
        var m = new ControlModel(fx, null);
        var now = new DateTime(2026, 11, 29, 20, 0, 0);
        m.Clock = () => now;
        var sw = new StringWriter();
        int changes = 0;
        m.RecordingChanged += () => changes++;
        m.StartRecording(new VolumeRecorder(sw, now));
        m.Refresh();
        now = now.AddSeconds(1);
        m.MarkRecording("alto");
        m.Refresh();
        Assert.Equal(2, m.Recorder!.Rows);
        now = now + VolumeRecorder.MaxDuration;
        m.Refresh();
        Assert.Null(m.Recorder);
        Assert.Equal(2, changes);
        Assert.Contains(",alto", sw.ToString());
    }
}

public class UserPresetTests
{
    [Fact]
    public void SaveApplyRenameAndDelete()
    {
        var m = new ControlModel(new FakeEffect(), null);
        m.SelectProfile(ProfileId.ClearDialogue);
        m.SetCompression(0.8f);
        Assert.True(m.SavePreset("  Pelis   de noche "));
        Assert.Equal("Pelis de noche", m.Settings.PresetName);
        Assert.Single(m.UserPresets);

        m.SelectProfile(ProfileId.Music);
        Assert.Null(m.Settings.PresetName);
        m.SetVolumePercent(40);
        m.ApplyPreset("Pelis de noche");
        Assert.Equal(0.8f, m.Settings.Compression, 0.001f);
        Assert.Equal("Pelis de noche", m.Settings.PresetName);
        Assert.Equal(40f, m.VolumePercent, 0.6f);         // the output volume is kept

        m.SetIntensity(0.2f);                           // editing leaves the preset untouched
        Assert.Null(m.Settings.PresetName);
        Assert.NotEqual(0.2f, m.UserPresets[0].Settings.Intensity);

        Assert.True(m.SavePreset("PELIS DE NOCHE"));    // same name: replaced, not duplicated
        Assert.Single(m.UserPresets);
        Assert.Equal(0.2f, m.UserPresets[0].Settings.Intensity, 0.001f);

        m.DeletePreset(m.UserPresets[0].Name);
        Assert.Empty(m.UserPresets);
        Assert.Null(m.Settings.PresetName);
    }

    [Fact]
    public void RejectsEmptyNamesAndTooMany()
    {
        var m = new ControlModel(new FakeEffect(), null);
        Assert.False(m.SavePreset("   "));
        for (int i = 0; i < ControlModel.MaxPresets; i++) Assert.True(m.SavePreset($"P{i}"));
        Assert.False(m.SavePreset("uno más"));
        Assert.Equal(ControlModel.MaxPresetName, ControlModel.CleanPresetName(new string('x', 50))!.Length);
    }

    [Fact]
    public void PresetsSurviveSaveAndLoad()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sc-presets-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(dir, dir);
            var m = new ControlModel(new FakeEffect(), store);
            m.SelectProfile(ProfileId.VolumeCap);
            m.SavePreset("Techo suave");
            m.Flush(force: true);
            var loaded = store.Load();
            Assert.Equal("Techo suave", Assert.Single(loaded.UserPresets).Name);
            Assert.True(loaded.UserPresets[0].Settings.CapMode);
            Assert.Equal("Techo suave", loaded.Current.PresetName);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}

