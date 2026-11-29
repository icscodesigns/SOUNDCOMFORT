// SoundComfort - complete real-time processing chain.
// Copyright (c) icscodesings. All rights reserved.
#pragma once

#include <cstdint>
#include <vector>

#include "soundcomfort/Dsp.h"
#include "soundcomfort/Limiter.h"
#include "soundcomfort/LoudnessMeter.h"
#include "soundcomfort/MultibandCompressor.h"
#include "soundcomfort/VoiceDetector.h"

namespace sc {

// User-facing parameters. Values are clamped by Engine::setParams().
struct Params {
    bool enabled = true;          // false = transparent bypass (same latency, no clicks)
    float targetLufs = -20.0f;    // comfort level (-30 .. -12 LUFS)
    float intensity = 0.7f;       // 0..1: how much of the loudness error the leveler corrects
    float compression = 0.5f;     // 0..1: natural .. intense
    float dialog = 0.5f;          // 0..1: dialogue priority
    bool peakProtection = true;   // limiter ceiling at ceilingDb (else -0.1 dBTP)
    float ceilingDb = -1.0f;      // -6 .. -1 dBTP
    float outputGainDb = 0.0f;    // master output (-60 .. +6 dB)
    float bypassGainDb = 0.0f;    // gain on the original when bypassed (A/B at equal loudness)
    bool capMode = false;         // volume cap: only cut what exceeds targetLufs (+ small lift, see intensity)
    float maxBoostDb = 28.0f;     // 0..32: most the leveler may raise quiet passages and dialogue
    float riseSpeed = 0.5f;       // 0..1: how fast quiet passages/dialogue are brought up (and voice sensitivity)
};

enum class Profile : int { CinemaBalanced = 0, ClearDialogue = 1, NightLowVolume = 2, Music = 3, Custom = 4, VolumeCap = 5 };

// Preset values shared by the engine tools and the control app.
Params profileParams(Profile p);

struct Meters {
    float inputMomentaryLufs = kMinDb;
    float inputShortTermLufs = kMinDb;
    float outputMomentaryLufs = kMinDb;
    float outputShortTermLufs = kMinDb;
    float levelerGainDb = 0;      // slow automatic gain (+ boosts, - cuts)
    float compressorGainDb = 0;   // most negative band gain in the last block
    float upwardGainDb = 0;       // largest upward band gain
    float limiterGainDb = 0;      // limiter gain reduction (<= 0)
    float dialogBoostDb = 0;      // current dialogue enhancement
    float voiceProbability = 0;   // 0..1
    float inputPeakDb = kMinDb;
    float outputPeakDb = kMinDb;
    float bypassMix = 0;          // 0 = processed, 1 = original
};

class Engine {
public:
    // Allocates everything. Must be called before process(), outside the real-time thread.
    void prepare(double sampleRate, int channels, int maxBlockFrames);
    void reset();

    // Real-time safe. Takes effect progressively (smoothed).
    void setParams(const Params& p);
    const Params& params() const { return params_; }

    // In-place processing of interleaved float audio. Real-time safe.
    void process(float* interleaved, int frames);

    const Meters& meters() const { return meters_; }
    int latencyFrames() const { return limiter_.latency(); }
    double sampleRate() const { return sampleRate_; }
    int channels() const { return channels_; }

private:
    void processChunk(float* x, int frames);
    void updateLeveler();
    void updateCap(double shortL, double momL);
    bool dialogueRecent() const;
    void updateCompressorSettings();
    void updateDialogFilters(float voice);
    void applyDialog(float* x, int frames);

    double sampleRate_ = 48000;
    int channels_ = 2;
    int chunk_ = 480;
    Params params_;

    LoudnessMeter inMeter_, outMeter_;
    VoiceDetector vad_;
    MultibandCompressor comp_;
    Limiter limiter_;

    // Leveler (slow AGC).
    double levelerTargetDb_ = 0, levelerGainDb_ = 0;
    double compAvgDb_ = 0;         // average compressor reduction (make-up gain)
    float compStepMinDb_ = 0;      // strongest compressor reduction in the current 100 ms step
    bool burstActive_ = false;
    double fastPower_ = 0;         // 30 ms input power for the burst guard     // the burst ceiling is holding the gain down
    double voicePower_ = 0;        // running power of voiced 100 ms steps
    double secondsSinceVoice_ = 1e9;
    bool voiceStep_ = false;       // last 100 ms step judged as dialogue
    int rejectedVoiceSteps_ = 0;   // consecutive speech steps far louder than the stored dialogue level

    // Dialogue enhancement.
    float dialogVoice_ = 0;        // smoothed voice probability used for EQ
    float presenceDb_ = 0, lowDuckDb_ = 0, centerDb_ = 0;
    std::vector<Biquad> presence_, lowShelf_;
    Biquad midPresence_;

    // Output gain and bypass.
    float outGain_ = 1.0f;
    float bypassMix_ = 0.0f;       // 0 = wet, 1 = dry
    float dryGain_ = 1.0f;
    std::vector<float> dryDelay_;
    int dryPos_ = 0;
    std::vector<float> dry_;       // scratch, one chunk
    bool compressorDirty_ = true;
    float lastTarget_ = 1e9f, lastCompression_ = -1.0f;

    Meters meters_;
};

}  // namespace sc
