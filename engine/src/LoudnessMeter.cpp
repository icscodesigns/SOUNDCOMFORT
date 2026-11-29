// SoundComfort - ITU-R BS.1770 loudness meter.
// Copyright (c) icscodesings. All rights reserved.
#include "soundcomfort/LoudnessMeter.h"

#include <algorithm>
#include <cmath>

namespace sc {

namespace {
constexpr int kShortSteps = 30;     // 3 s
constexpr int kMomentarySteps = 4;  // 400 ms
}  // namespace

double LoudnessMeter::powerToLufs(double power) {
    return power > 1e-15 ? -0.691 + 10.0 * std::log10(power) : static_cast<double>(kMinDb);
}

void LoudnessMeter::prepare(double sampleRate, int channels, bool keepHistory) {
    sampleRate_ = sampleRate;
    channels_ = std::max(1, channels);
    stepLength_ = std::max(1, static_cast<int>(std::lround(sampleRate * 0.1)));
    shelf_.assign(channels_, Biquad{});
    highpass_.assign(channels_, Biquad{});
    weights_.resize(channels_);
    const BiquadCoeffs s = makeKShelf(sampleRate);
    const BiquadCoeffs h = makeKHighpass(sampleRate);
    for (int c = 0; c < channels_; ++c) {
        shelf_[c].c = s;
        highpass_[c].c = h;
        weights_[c] = channelWeight(c, channels_);
    }
    steps_.assign(kShortSteps, 0.0);
    keepHistory_ = keepHistory;
    reset();
}

void LoudnessMeter::reset() {
    for (auto& b : shelf_) b.reset();
    for (auto& b : highpass_) b.reset();
    std::fill(steps_.begin(), steps_.end(), 0.0);
    stepPos_ = 0;
    stepAccum_ = 0;
    stepWrite_ = 0;
    stepsFilled_ = 0;
    momentaryLufs_ = shortTermLufs_ = kMinDb;
    lastStepPower_ = 0;
    stepCount_ = 0;
    momentaryPowerHistory_.clear();
    shortHistory_.clear();
}

bool LoudnessMeter::process(const float* x, int frames) {
    bool completed = false;
    for (int i = 0; i < frames; ++i) {
        double sum = 0;
        const float* frame = x + static_cast<size_t>(i) * channels_;
        for (int c = 0; c < channels_; ++c) {
            const double y = highpass_[c].process(shelf_[c].process(frame[c]));
            sum += weights_[c] * y * y;
        }
        stepAccum_ += sum;
        if (++stepPos_ >= stepLength_) {
            completeStep();
            completed = true;
        }
    }
    return completed;
}

void LoudnessMeter::completeStep() {
    lastStepPower_ = stepAccum_ / stepLength_;
    stepAccum_ = 0;
    stepPos_ = 0;
    steps_[stepWrite_] = lastStepPower_;
    stepWrite_ = (stepWrite_ + 1) % kShortSteps;
    stepsFilled_ = std::min(stepsFilled_ + 1, kShortSteps);
    ++stepCount_;

    double mom = 0, sht = 0;
    const int momN = std::min(stepsFilled_, kMomentarySteps);
    for (int k = 0; k < stepsFilled_; ++k) {
        const double p = steps_[(stepWrite_ - 1 - k + kShortSteps) % kShortSteps];
        sht += p;
        if (k < momN) mom += p;
    }
    mom /= momN;
    sht /= stepsFilled_;
    momentaryLufs_ = powerToLufs(mom);
    shortTermLufs_ = powerToLufs(sht);

    if (keepHistory_) {
        if (stepsFilled_ >= kMomentarySteps) momentaryPowerHistory_.push_back(mom);
        if (stepsFilled_ >= kShortSteps) shortHistory_.push_back(shortTermLufs_);
    }
}

double LoudnessMeter::integratedLufs() const {
    // BS.1770-4 gating: absolute -70 LUFS, then relative -10 LU.
    double sum = 0;
    int n = 0;
    for (double p : momentaryPowerHistory_) {
        if (powerToLufs(p) > -70.0) {
            sum += p;
            ++n;
        }
    }
    if (n == 0) return kMinDb;
    const double relGate = powerToLufs(sum / n) - 10.0;
    sum = 0;
    n = 0;
    for (double p : momentaryPowerHistory_) {
        const double l = powerToLufs(p);
        if (l > -70.0 && l > relGate) {
            sum += p;
            ++n;
        }
    }
    return n ? powerToLufs(sum / n) : static_cast<double>(kMinDb);
}

double LoudnessMeter::loudnessRange() const {
    // EBU Tech 3342: short-term values, abs gate -70, relative gate -20 LU, 10th..95th percentile.
    std::vector<double> v;
    double sum = 0;
    for (double l : shortHistory_) {
        if (l > -70.0) {
            v.push_back(l);
            sum += std::pow(10.0, (l + 0.691) / 10.0);
        }
    }
    if (v.size() < 2) return 0.0;
    const double relGate = powerToLufs(sum / v.size()) - 20.0;
    std::vector<double> g;
    for (double l : v)
        if (l > relGate) g.push_back(l);
    if (g.size() < 2) return 0.0;
    std::sort(g.begin(), g.end());
    auto pct = [&](double q) { return g[static_cast<size_t>(std::lround(q * (g.size() - 1)))]; };
    return pct(0.95) - pct(0.10);
}

}  // namespace sc
