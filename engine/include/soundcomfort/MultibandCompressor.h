// SoundComfort - 3-band dynamics processor (downward + gentle upward compression).
// Copyright (c) icscodesings. All rights reserved.
#pragma once

#include <vector>

#include "soundcomfort/Dsp.h"

namespace sc {

struct BandSettings {
    float thresholdDb = -20;   // RMS level where downward compression starts
    float ratio = 2;           // downward ratio
    float kneeDb = 6;
    float attackSec = 0.005f;
    float releaseSec = 0.15f;
    float rmsSec = 0.01f;
    float upThresholdDb = -60; // below this level, gentle upward gain (mid band only)
    float upMaxDb = 0;         // max upward gain
    float upFloorDb = -90;     // no upward gain below the noise floor
};

// Linkwitz-Riley 4th order crossovers at ~150 Hz and ~3 kHz with phase
// compensation, so that the three bands sum back flat when no gain is applied.
// Gain is linked across channels to keep the stereo / surround image.
class MultibandCompressor {
public:
    static constexpr int kBands = 3;

    void prepare(double sampleRate, int channels, float lowCrossHz = 150.f, float highCrossHz = 3000.f);
    void reset();
    void setBand(int band, const BandSettings& s);

    void process(float* interleaved, int frames);

    // Most negative gain applied in the last block (dB, <= 0) and largest upward gain (>= 0).
    float lastReductionDb() const { return lastReductionDb_; }
    float lastUpwardDb() const { return lastUpwardDb_; }

private:
    struct BandState {
        BandSettings s;
        double rmsCoef = 0, attackCoef = 0, releaseCoef = 0;
        double power = 0;
        double gainDb = 0;
    };
    float gainComputer(const BandSettings& s, double levelDb) const;

    double sampleRate_ = 48000;
    int channels_ = 2;
    // Per channel: LR4 = two cascaded Butterworth biquads.
    std::vector<Biquad> lp1a_, lp1b_, hp1a_, hp1b_;  // crossover 1
    std::vector<Biquad> lp2a_, lp2b_, hp2a_, hp2b_;  // crossover 2
    std::vector<Biquad> apLa_, apLb_, apHa_, apHb_;  // allpass for the low band at crossover 2
    BandState bands_[kBands];
    std::vector<float> bandBuf_;  // scratch: 3 bands x channels for one frame
    float lastReductionDb_ = 0, lastUpwardDb_ = 0;
};

}  // namespace sc
