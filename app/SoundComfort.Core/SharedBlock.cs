// SoundComfort - managed mirror of shared/SharedBlock.h.
// Copyright (c) icscodesings. All rights reserved.
using System.Runtime.InteropServices;

namespace SoundComfort.Core;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct SharedSettings
{
    public uint Enabled;
    public float TargetLufs;
    public float Intensity;
    public float Compression;
    public float Dialog;
    public uint PeakProtection;
    public float CeilingDb;
    public float OutputGainDb;
    public uint Profile;
    public float BypassGainDb;
    public uint CapMode;
    public uint ExtFlags;
    public float MaxBoostDb;
    public float RiseSpeed;
    private uint _r4, _r5;

    public static SharedSettings From(AudioSettings s)
    {
        var c = s.Clamped();
        return new SharedSettings
        {
            Enabled = c.Enabled ? 1u : 0u,
            TargetLufs = c.TargetLufs,
            Intensity = c.Intensity,
            Compression = c.Compression,
            Dialog = c.Dialog,
            PeakProtection = c.PeakProtection ? 1u : 0u,
            CeilingDb = c.CeilingDb,
            OutputGainDb = c.OutputGainDb,
            Profile = (uint)c.Profile,
            BypassGainDb = c.BypassGainDb,
            CapMode = c.CapMode ? 1u : 0u,
            ExtFlags = 1u,
            MaxBoostDb = c.MaxBoostDb,
            RiseSpeed = c.RiseSpeed,
        };
    }

    public readonly byte[] ToBytes()
    {
        var bytes = new byte[Marshal.SizeOf<SharedSettings>()];
        MemoryMarshal.Write(bytes, in this);
        return bytes;
    }
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct SharedMeters
{
    public float InputMomentaryLufs;
    public float InputShortTermLufs;
    public float OutputMomentaryLufs;
    public float OutputShortTermLufs;
    public float LevelerGainDb;
    public float CompressorGainDb;
    public float UpwardGainDb;
    public float LimiterGainDb;
    public float DialogBoostDb;
    public float VoiceProbability;
    public float InputPeakDb;
    public float OutputPeakDb;
    public float BypassMix;
    public uint SampleRate;
    public uint Channels;
    public uint LatencyFrames;
    public ulong ProcessedBlocks;
    public ulong LastUpdateMs;
    private unsafe fixed uint _reserved[12];

    public readonly double LatencyMs => SampleRate > 0 ? LatencyFrames * 1000.0 / SampleRate : 0;
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct SharedBlock
{
    public const uint Magic = 0x464D4353;  // "SCMF"
    public const string Name = @"Global\SoundComfort.Shared.v1";
    /// <summary>Fallback used when the effect runs in a process without the global-object privilege (tests).</summary>
    public const string LocalName = @"Local\SoundComfort.Shared.v1";
    public const int Size = 256;

    public uint MagicValue;
    public uint Version;
    public int SettingsSeq;
    private uint _pad0;
    public SharedSettings Settings;
    public int MetersSeq;
    private uint _pad1;
    public SharedMeters Meters;
    public int ActiveInstances;
    private unsafe fixed uint _reserved[9];

    public static readonly int SettingsSeqOffset = (int)Marshal.OffsetOf<SharedBlock>(nameof(SettingsSeq));
    public static readonly int SettingsOffset = (int)Marshal.OffsetOf<SharedBlock>(nameof(Settings));
    public static readonly int MetersSeqOffset = (int)Marshal.OffsetOf<SharedBlock>(nameof(MetersSeq));
    public static readonly int MetersOffset = (int)Marshal.OffsetOf<SharedBlock>(nameof(Meters));
    public static readonly int ActiveInstancesOffset = (int)Marshal.OffsetOf<SharedBlock>(nameof(ActiveInstances));
}

/// <summary>
/// Sequence-lock protocol over raw shared memory. Separated from the memory-mapped file
/// so it can be tested with any buffer.
/// </summary>
public sealed unsafe class SharedBlockAccess
{
    private readonly byte* _base;

    public SharedBlockAccess(byte* basePointer) => _base = basePointer;

    public bool IsValid => *(uint*)_base == SharedBlock.Magic;
    public int ActiveInstances => Volatile.Read(ref *(int*)(_base + SharedBlock.ActiveInstancesOffset));

    public void WriteSettings(in SharedSettings s)
    {
        ref int seq = ref *(int*)(_base + SharedBlock.SettingsSeqOffset);
        Interlocked.Increment(ref seq);  // odd: write in progress
        *(SharedSettings*)(_base + SharedBlock.SettingsOffset) = s;
        Interlocked.Increment(ref seq);  // even: consistent
    }

    public bool TryReadMeters(out SharedMeters meters)
    {
        ref int seq = ref *(int*)(_base + SharedBlock.MetersSeqOffset);
        for (int attempt = 0; attempt < 8; attempt++)
        {
            int s1 = Volatile.Read(ref seq);
            if ((s1 & 1) != 0) { Thread.SpinWait(20); continue; }
            meters = *(SharedMeters*)(_base + SharedBlock.MetersOffset);
            Interlocked.MemoryBarrier();
            if (Volatile.Read(ref seq) == s1) return true;
        }
        meters = default;
        return false;
    }

    public bool TryReadSettings(out SharedSettings settings)
    {
        ref int seq = ref *(int*)(_base + SharedBlock.SettingsSeqOffset);
        for (int attempt = 0; attempt < 8; attempt++)
        {
            int s1 = Volatile.Read(ref seq);
            if ((s1 & 1) != 0) { Thread.SpinWait(20); continue; }
            settings = *(SharedSettings*)(_base + SharedBlock.SettingsOffset);
            Interlocked.MemoryBarrier();
            if (Volatile.Read(ref seq) == s1) return true;
        }
        settings = default;
        return false;
    }
}
