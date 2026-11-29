// SoundComfort - lightweight speech (dialogue) detector.
// Copyright (c) icscodesings. All rights reserved.
#pragma once

#include "soundcomfort/Dsp.h"

namespace sc {

// Heuristic voice activity detector designed to run inside the Windows audio
// engine: no allocations, a few biquads per sample and some math every 10 ms.
//
// Features (computed on a mono "dialogue" mix, every 10 ms):
//  * speech-band ratio: energy in 300-3400 Hz relative to the full band;
//  * syllabic modulation: how much the speech-band level fluctuates at 2-10 Hz,
//    which is high for speech and low for sustained music or rumble;
//  * low-band dominance penalty for explosions and effects.
class VoiceDetector {
public:
    void prepare(double sampleRate);
    void reset();

    // Mono input sample by sample (call once per frame).
    inline void push(float mono);

    // Smoothed probability 0..1 and debounced decision.
    float probability() const { return prob_; }
    bool active() const { return active_; }

    // 0..1: higher = speech is recognised sooner (lower probability threshold). 0.5 = default.
    void setSensitivity(float s) { onThreshold_ = 0.6f - 0.3f * (s - 0.5f); offThreshold_ = onThreshold_ - 0.2f; }

private:
    void analyzeFrame();

    double sampleRate_ = 48000;
    int frameLength_ = 480;
    int framePos_ = 0;
    Biquad bandHp_, bandLp_, fullHp_, lowLp_;
    double eBand_ = 0, eFull_ = 0, eLow_ = 0;

    // 100 Hz control-rate state.
    double modFast_ = 0, modSlow_ = 0, modEnergy_ = 0, ratioSmooth_ = 0, lowSmooth_ = 0;
    bool primed_ = false;
    float prob_ = 0;
    bool active_ = false;
    int hangover_ = 0;
    float onThreshold_ = 0.6f, offThreshold_ = 0.4f;
};

inline void VoiceDetector::push(float mono) {
    const double full = fullHp_.process(mono);
    const double band = bandLp_.process(bandHp_.process(full));
    const double low = lowLp_.process(full);
    eFull_ += full * full;
    eBand_ += band * band;
    eLow_ += low * low;
    if (++framePos_ >= frameLength_) analyzeFrame();
}

}  // namespace sc
