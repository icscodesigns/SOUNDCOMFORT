// SoundComfort - memory layout shared between the audio effect and the control app.
// Copyright (c) icscodesings. All rights reserved.
//
// The effect (inside audiodg.exe) creates the named mapping; the app opens it.
// Both sides use a sequence lock: the writer makes the sequence odd, writes,
// then makes it even again; readers retry if the sequence changed or is odd.
// Nobody ever blocks, so the real-time audio thread can never be stalled.
//
// Keep this file in sync with app/SoundComfort.Core/SharedBlock.cs (offsets are tested).
#pragma once

#include <cstdint>

namespace sc {

constexpr uint32_t kSharedMagic = 0x464D4353;  // "SCMF"
constexpr uint32_t kSharedVersion = 1;
constexpr wchar_t kSharedName[] = L"Global\\SoundComfort.Shared.v1";
// Used only when the host process may not create global objects (tests run as a normal user).
// The audio engine service always has that privilege, so the app looks for the global name first.
constexpr wchar_t kSharedNameLocal[] = L"Local\\SoundComfort.Shared.v1";
constexpr wchar_t kSettingsFile[] = L"SoundComfort\\settings.bin";  // under %ProgramData%

#pragma pack(push, 4)
struct SharedSettings {          // 64 bytes
    uint32_t enabled;
    float targetLufs;
    float intensity;
    float compression;
    float dialog;
    uint32_t peakProtection;
    float ceilingDb;
    float outputGainDb;
    uint32_t profile;
    float bypassGainDb;          // A/B: gain on the original when disabled
    uint32_t capMode;            // 1 = volume cap (comfort level is a ceiling)
    uint32_t extFlags;           // bit 0: maxBoostDb / riseSpeed are valid
    float maxBoostDb;            // most the leveler may raise anything (dB)
    float riseSpeed;             // 0..1 how fast quiet passages and dialogue come up
    uint32_t reserved[2];
};

struct SharedMeters {            // 128 bytes
    float inputMomentaryLufs;
    float inputShortTermLufs;
    float outputMomentaryLufs;
    float outputShortTermLufs;
    float levelerGainDb;
    float compressorGainDb;
    float upwardGainDb;
    float limiterGainDb;
    float dialogBoostDb;
    float voiceProbability;
    float inputPeakDb;
    float outputPeakDb;
    float bypassMix;
    uint32_t sampleRate;
    uint32_t channels;
    uint32_t latencyFrames;
    uint64_t processedBlocks;
    uint64_t lastUpdateMs;       // GetTickCount64() of the last update
    uint32_t reserved[12];
};

struct SharedBlock {             // 256 bytes
    uint32_t magic;
    uint32_t version;
    volatile int32_t settingsSeq;
    uint32_t pad0;
    SharedSettings settings;     // offset 16
    volatile int32_t metersSeq;  // offset 80
    uint32_t pad1;
    SharedMeters meters;         // offset 88
    volatile int32_t activeInstances;  // offset 216
    uint32_t reserved[9];
};
#pragma pack(pop)

static_assert(sizeof(SharedSettings) == 64, "layout");
static_assert(sizeof(SharedMeters) == 128, "layout");
static_assert(sizeof(SharedBlock) == 256, "layout");

}  // namespace sc
