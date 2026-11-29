// SoundComfort - tests for settings, scales, shared memory protocol and status text.
// Copyright (c) icscodesings. All rights reserved.
using System.Runtime.InteropServices;
using SoundComfort.Core;

namespace SoundComfort.Core.Tests;

public class ScalesTests
{
    [Theory]
    [InlineData(1f, -30f)]
    [InlineData(6f, -20f)]
    [InlineData(10f, -12f)]
    [InlineData(0f, -30f)]
    [InlineData(99f, -12f)]
    public void ComfortLevelMapsToLufs(float level, float lufs) => Assert.Equal(lufs, Scales.ComfortToLufs(level), 0.001f);

    [Fact]
    public void ComfortRoundTrips()
    {
        for (float l = 1; l <= 10; l += 0.5f)
            Assert.Equal(l, Scales.LufsToComfort(Scales.ComfortToLufs(l)), 0.001f);
    }

    [Theory]
    [InlineData(100f, 0f)]
    [InlineData(50f, -12.04f)]
    [InlineData(0f, -60f)]
    public void VolumeTaper(float percent, float db) => Assert.Equal(db, Scales.VolumePercentToDb(percent), 0.1f);

    [Fact]
    public void VolumeRoundTrips()
    {
        for (float p = 5; p <= 100; p += 5)
            Assert.Equal(p, Scales.DbToVolumePercent(Scales.VolumePercentToDb(p)), 0.01f);
    }

    [Theory]
    [InlineData(0.1f, "Natural")]
    [InlineData(0.5f, "Moderada")]
    [InlineData(0.9f, "Intensa")]
    public void CompressionWords(float c, string word) => Assert.Equal(word, Scales.CompressionWord(c));
}

public class ProfileTests
{
    [Fact]
    public void EveryProfileIsListedAndValid()
    {
        foreach (var info in Profiles.All)
        {
            var s = Profiles.Get(info.Id);
            Assert.Equal(s, s.Clamped());
            Assert.Equal(info.Id, s.Profile);
        }
        Assert.Equal(6, Profiles.All.Count);
        Assert.Equal(Profiles.All.Count, Profiles.All.Select(p => p.Id).Distinct().Count());
    }

    [Fact]
    public void VolumeCapProfileReachesTheEffect()
    {
        var cap = Profiles.Get(ProfileId.VolumeCap);
        Assert.True(cap.CapMode);
        Assert.False(Profiles.Get(ProfileId.CinemaBalanced).CapMode);
        Assert.Equal(1u, SharedSettings.From(cap).CapMode);
        Assert.Equal(64, System.Runtime.InteropServices.Marshal.SizeOf<SharedSettings>());
        Assert.Equal("Techo de volumen", Profiles.Info(ProfileId.VolumeCap).Name);
    }

    [Fact]
    public void NightProfileIsQuieterAndMoreCompressed()
    {
        var cine = Profiles.Get(ProfileId.CinemaBalanced);
        var night = Profiles.Get(ProfileId.NightLowVolume);
        Assert.True(night.TargetLufs < cine.TargetLufs);
        Assert.True(night.Compression > cine.Compression);
    }

    [Fact]
    public void ApplyingAProfileKeepsOnOffAndVolume()
    {
        var current = Profiles.Get(ProfileId.CinemaBalanced) with { Enabled = false, OutputGainDb = -6, BypassGainDb = 3 };
        var music = Profiles.Apply(current, ProfileId.Music);
        Assert.False(music.Enabled);
        Assert.Equal(-6, music.OutputGainDb);
        Assert.Equal(0, music.BypassGainDb);
        Assert.Equal(ProfileId.Music, music.Profile);
        Assert.Equal(Profiles.Get(ProfileId.Music).Compression, music.Compression);
    }

    [Fact]
    public void CustomProfileUsesSavedValues()
    {
        var custom = new AudioSettings { TargetLufs = -15, Dialog = 1, Profile = ProfileId.Custom };
        var applied = Profiles.Apply(new AudioSettings(), ProfileId.Custom, custom);
        Assert.Equal(-15, applied.TargetLufs);
        Assert.Equal(1, applied.Dialog);
    }

    [Fact]
    public void ClampRejectsInvalidNumbers()
    {
        var s = new AudioSettings { TargetLufs = float.NaN, Intensity = 5, CeilingDb = 3, OutputGainDb = float.PositiveInfinity }.Clamped();
        Assert.Equal(-20, s.TargetLufs);
        Assert.Equal(1, s.Intensity);
        Assert.Equal(-1, s.CeilingDb);
        Assert.Equal(0, s.OutputGainDb);
    }
}

public class SharedBlockTests
{
    // Offsets must match shared/SharedBlock.h exactly (the C++ side static_asserts the sizes).
    [Fact]
    public void LayoutMatchesNativeHeader()
    {
        Assert.Equal(64, Marshal.SizeOf<SharedSettings>());
        Assert.Equal(128, Marshal.SizeOf<SharedMeters>());
        Assert.Equal(256, Marshal.SizeOf<SharedBlock>());
        Assert.Equal(8, SharedBlock.SettingsSeqOffset);
        Assert.Equal(16, SharedBlock.SettingsOffset);
        Assert.Equal(80, SharedBlock.MetersSeqOffset);
        Assert.Equal(88, SharedBlock.MetersOffset);
        Assert.Equal(216, SharedBlock.ActiveInstancesOffset);
        Assert.Equal(36, (int)Marshal.OffsetOf<SharedSettings>(nameof(SharedSettings.BypassGainDb)));
        Assert.Equal(64, (int)Marshal.OffsetOf<SharedMeters>(nameof(SharedMeters.ProcessedBlocks)));
    }

    [Fact]
    public unsafe void SettingsWriteUsesSequenceLock()
    {
        var mem = new byte[SharedBlock.Size];
        fixed (byte* p = mem)
        {
            *(uint*)p = SharedBlock.Magic;
            var access = new SharedBlockAccess(p);
            Assert.True(access.IsValid);
            var s = SharedSettings.From(new AudioSettings { TargetLufs = -25, Enabled = false, BypassGainDb = 4 });
            access.WriteSettings(s);
            Assert.Equal(2, *(int*)(p + SharedBlock.SettingsSeqOffset));
            Assert.True(access.TryReadSettings(out var back));
            Assert.Equal(-25, back.TargetLufs);
            Assert.Equal(0u, back.Enabled);
            Assert.Equal(4, back.BypassGainDb);
        }
    }

    [Fact]
    public unsafe void ReaderRejectsTornWrites()
    {
        var mem = new byte[SharedBlock.Size];
        fixed (byte* p = mem)
        {
            *(uint*)p = SharedBlock.Magic;
            *(int*)(p + SharedBlock.MetersSeqOffset) = 3;  // writer in progress
            var access = new SharedBlockAccess(p);
            Assert.False(access.TryReadMeters(out _));
            *(int*)(p + SharedBlock.MetersSeqOffset) = 4;
            *(float*)(p + SharedBlock.MetersOffset + 4) = -21.5f;  // inputShortTermLufs
            Assert.True(access.TryReadMeters(out var m));
            Assert.Equal(-21.5f, m.InputShortTermLufs);
        }
    }

    [Fact]
    public void SettingsFileHasNativeSize() =>
        Assert.Equal(64, SharedSettings.From(new AudioSettings()).ToBytes().Length);
}

public class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sc-tests-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void SavesAndLoadsConfiguration()
    {
        var store = new SettingsStore(Path.Combine(_dir, "user"), Path.Combine(_dir, "machine"));
        var cfg = new AppConfig { Current = Profiles.Get(ProfileId.NightLowVolume) with { BypassGainDb = 5 }, FirstRunCompleted = true };
        store.Save(cfg);
        var loaded = store.Load();
        Assert.True(loaded.FirstRunCompleted);
        Assert.Equal(ProfileId.NightLowVolume, loaded.Current.Profile);
        Assert.Equal(0, loaded.Current.BypassGainDb);  // A/B state is never persisted
        var bin = File.ReadAllBytes(store.EffectSettingsPath);
        Assert.Equal(64, bin.Length);
        Assert.Equal(-26f, BitConverter.ToSingle(bin, 4));
    }

    [Fact]
    public void DamagedFileFallsBackToDefaults()
    {
        var store = new SettingsStore(Path.Combine(_dir, "user"), Path.Combine(_dir, "machine"));
        Directory.CreateDirectory(Path.Combine(_dir, "user"));
        File.WriteAllText(store.ConfigPath, "{ esto no es json");
        var cfg = store.Load();
        Assert.Equal(ProfileId.CinemaBalanced, cfg.Current.Profile);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }
}

public class StatusTextTests
{
    private static SharedMeters Meters(float inS, float outS, float lev = 0, float comp = 0, float lim = 0, float voice = 0) =>
        new() { InputShortTermLufs = inS, OutputShortTermLufs = outS, LevelerGainDb = lev, CompressorGainDb = comp, LimiterGainDb = lim, VoiceProbability = voice };

    [Fact]
    public void WaitingWhenEffectNotRunning() =>
        Assert.Equal("Esperando audio", StatusText.Describe(EffectState.Waiting, default, new AudioSettings()).Headline);

    [Fact]
    public void InComfortZone()
    {
        var s = StatusText.Describe(EffectState.Active, Meters(-30, -21, lev: 8, voice: 0.9f), new AudioSettings());
        Assert.True(s.InComfortZone);
        Assert.Equal("En tu nivel", s.Headline);
        Assert.StartsWith("Subiendo diálogo +8", s.Detail);
    }

    [Fact]
    public void ExplosionIsContained()
    {
        var s = StatusText.Describe(EffectState.Active, Meters(-10, -18, lev: -4, comp: -6, lim: -2), new AudioSettings());
        Assert.StartsWith("Conteniendo un pico fuerte", s.Detail);
        Assert.Contains("12", s.Detail);
    }

    [Fact]
    public void AbGainMatchesLoudness()
    {
        Assert.Equal(-6f, StatusText.AbMatchGainDb(Meters(-14, -20)), 0.001f);
        Assert.Equal(0f, StatusText.AbMatchGainDb(Meters(-80, -20)), 0.001f);
        Assert.Equal(24f, StatusText.AbMatchGainDb(Meters(-55, -20)), 0.001f);
    }
}
