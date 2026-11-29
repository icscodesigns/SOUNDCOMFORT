// SoundComfort - ITU-R BS.1770 loudness meter (momentary, short-term, integrated).
// Copyright (c) icscodesings. All rights reserved.
#pragma once

#include <cstdint>
#include <vector>

#include "soundcomfort/Dsp.h"

namespace sc {

// Real-time safe after prepare(): measures K-weighted loudness in 100 ms steps.
// Momentary = last 400 ms, short-term = last 3 s, as in EBU R128.
class LoudnessMeter {
public:
    void prepare(double sampleRate, int channels, bool keepHistory = false);
    void reset();

    // Feeds `frames` interleaved frames. Returns true if at least one 100 ms step completed.
    bool process(const float* interleaved, int frames);

    double momentaryLufs() const { return momentaryLufs_; }
    double shortTermLufs() const { return shortTermLufs_; }
    // Mean-square power of the most recent 100 ms step (K-weighted, channel-weighted).
    double lastStepPower() const { return lastStepPower_; }
    uint64_t stepCount() const { return stepCount_; }

    // Offline only (keepHistory = true): gated integrated loudness and loudness range.
    double integratedLufs() const;
    double loudnessRange() const;
    const std::vector<double>& shortTermHistory() const { return shortHistory_; }

    static double powerToLufs(double power);

private:
    void completeStep();

    double sampleRate_ = 48000;
    int channels_ = 2;
    int stepLength_ = 4800;
    int stepPos_ = 0;
    double stepAccum_ = 0;
    std::vector<Biquad> shelf_, highpass_;
    std::vector<double> weights_;
    std::vector<double> steps_;  // ring of the last 30 step powers
    int stepWrite_ = 0;
    int stepsFilled_ = 0;
    double momentaryLufs_ = kMinDb;
    double shortTermLufs_ = kMinDb;
    double lastStepPower_ = 0;
    uint64_t stepCount_ = 0;

    bool keepHistory_ = false;
    std::vector<double> momentaryPowerHistory_;
    std::vector<double> shortHistory_;
};

}  // namespace sc
