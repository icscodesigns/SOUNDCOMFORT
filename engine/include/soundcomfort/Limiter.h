// SoundComfort - look-ahead true-peak limiter.
// Copyright (c) icscodesings. All rights reserved.
#pragma once

#include <vector>

namespace sc {

// Brick-wall limiter with 5 ms look-ahead and 4x oversampled inter-sample peak
// detection. The gain envelope is a sliding minimum followed by a box filter of
// the look-ahead length, which guarantees the gain has fully reached the
// required value when the peak leaves the delay line, without clicks.
class Limiter {
public:
    void prepare(double sampleRate, int channels);
    void reset();

    void setCeilingDb(float ceilingDb);

    // In-place processing of interleaved audio. Output is delayed by latency().
    void process(float* interleaved, int frames);

    int latency() const { return lookahead_ + kInterpDelay; }
    float lastGainReductionDb() const { return lastGrDb_; }

    static constexpr int kInterpDelay = 4;  // group delay of the peak interpolator
    static constexpr int kTaps = 8;         // taps per polyphase branch

private:
    float truePeak(int channelHistoryStart) const;

    int channels_ = 2;
    int lookahead_ = 240;
    float ceiling_ = 0.891f;
    double releaseCoef_ = 0.999;

    // Per channel input history for interpolation (ring of kTaps samples).
    std::vector<float> history_;
    int historyPos_ = 0;

    // Audio delay line (interleaved ring).
    std::vector<float> delay_;
    int delayLength_ = 0;
    int delayPos_ = 0;

    // Sliding minimum of required gain over (lookahead + 1) samples (monotonic deque).
    std::vector<float> dqValue_;
    std::vector<long long> dqIndex_;
    int dqHead_ = 0, dqTail_ = 0, dqCap_ = 0;
    long long sampleIndex_ = 0;

    // Box filter over the held minimum.
    std::vector<float> boxRing_;
    int boxPos_ = 0;
    double boxSum_ = 0;
    int boxSinceRecompute_ = 0;

    float gain_ = 1.0f;
    float lastGrDb_ = 0.0f;
};

}  // namespace sc
