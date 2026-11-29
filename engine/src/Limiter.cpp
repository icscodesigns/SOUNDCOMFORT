// SoundComfort - look-ahead true-peak limiter.
// Copyright (c) icscodesings. All rights reserved.
#include "soundcomfort/Limiter.h"

#include <algorithm>
#include <array>
#include <cmath>

#include "soundcomfort/Dsp.h"

namespace sc {

namespace {
// 4-phase, 8-tap windowed-sinc interpolation kernel (phases 1/4, 2/4, 3/4).
struct InterpKernel {
    std::array<std::array<float, Limiter::kTaps>, 3> h{};
    InterpKernel() {
        for (int ph = 1; ph <= 3; ++ph) {
            const double frac = ph / 4.0;
            double sum = 0;
            for (int k = 0; k < Limiter::kTaps; ++k) {
                // Tap k multiplies sample (n - 7 + k); the interpolated point lies at n - 4 + frac.
                const double t = (k - 7) - (-4 + frac);
                const double x = kPi * t;
                const double sinc = std::abs(t) < 1e-9 ? 1.0 : std::sin(x) / x;
                const double w = 0.5 + 0.5 * std::cos(kPi * t / 4.5);  // Hann window, half-width 4.5
                h[ph - 1][k] = static_cast<float>(sinc * w);
                sum += sinc * w;
            }
            for (int k = 0; k < Limiter::kTaps; ++k) h[ph - 1][k] = static_cast<float>(h[ph - 1][k] / sum);
        }
    }
};
const InterpKernel& kernel() {
    static const InterpKernel k;
    return k;
}
}  // namespace

void Limiter::prepare(double sampleRate, int channels) {
    kernel();  // build table outside the real-time path
    channels_ = std::max(1, channels);
    lookahead_ = std::max(1, static_cast<int>(std::lround(sampleRate * 0.005)));
    delayLength_ = lookahead_ + kInterpDelay;
    delay_.assign(static_cast<size_t>(delayLength_) * channels_, 0.0f);
    history_.assign(static_cast<size_t>(kTaps) * channels_, 0.0f);
    dqCap_ = lookahead_ + 4;
    dqValue_.assign(dqCap_, 1.0f);
    dqIndex_.assign(dqCap_, 0);
    boxRing_.assign(lookahead_, 1.0f);
    releaseCoef_ = onePoleCoef(sampleRate, 0.08);
    reset();
}

void Limiter::reset() {
    std::fill(delay_.begin(), delay_.end(), 0.0f);
    std::fill(history_.begin(), history_.end(), 0.0f);
    std::fill(boxRing_.begin(), boxRing_.end(), 1.0f);
    historyPos_ = 0;
    delayPos_ = 0;
    dqHead_ = dqTail_ = 0;
    sampleIndex_ = 0;
    boxPos_ = 0;
    boxSum_ = static_cast<double>(lookahead_);
    boxSinceRecompute_ = 0;
    gain_ = 1.0f;
    lastGrDb_ = 0.0f;
}

void Limiter::setCeilingDb(float ceilingDb) { ceiling_ = dbToLin(std::min(ceilingDb, 0.0f)); }

float Limiter::truePeak(int c) const {
    const float* h = &history_[static_cast<size_t>(c) * kTaps];
    // Oldest sample at historyPos_, newest at historyPos_ - 1.
    float peak = std::abs(h[(historyPos_ + 3) % kTaps]);  // the sample at n - 4
    const auto& kk = kernel().h;
    for (int ph = 0; ph < 3; ++ph) {
        float acc = 0;
        for (int k = 0; k < kTaps; ++k) acc += kk[ph][k] * h[(historyPos_ + k) % kTaps];
        peak = std::max(peak, std::abs(acc));
    }
    return peak;
}

void Limiter::process(float* x, int frames) {
    float grMax = 0.0f;
    const int window = lookahead_ + 1;
    for (int i = 0; i < frames; ++i) {
        float* frame = x + static_cast<size_t>(i) * channels_;

        // 1. Update interpolation history and estimate the true peak of sample n-4.
        float peak = 0.0f;
        for (int c = 0; c < channels_; ++c) history_[static_cast<size_t>(c) * kTaps + historyPos_] = frame[c];
        historyPos_ = (historyPos_ + 1) % kTaps;
        for (int c = 0; c < channels_; ++c) peak = std::max(peak, truePeak(c));
        const float required = peak > ceiling_ ? ceiling_ / peak : 1.0f;

        // 2. Sliding minimum over the last `window` required gains.
        while (dqTail_ != dqHead_ && dqValue_[(dqTail_ - 1 + dqCap_) % dqCap_] >= required)
            dqTail_ = (dqTail_ - 1 + dqCap_) % dqCap_;
        dqValue_[dqTail_] = required;
        dqIndex_[dqTail_] = sampleIndex_;
        dqTail_ = (dqTail_ + 1) % dqCap_;
        while (dqIndex_[dqHead_] <= sampleIndex_ - window) dqHead_ = (dqHead_ + 1) % dqCap_;
        const float held = dqValue_[dqHead_];
        ++sampleIndex_;

        // 3. Box filter over `lookahead_` held values (recomputed periodically to avoid drift).
        boxSum_ += held - boxRing_[boxPos_];
        boxRing_[boxPos_] = held;
        boxPos_ = (boxPos_ + 1) % lookahead_;
        if (++boxSinceRecompute_ >= 4096) {
            boxSum_ = 0;
            for (float v : boxRing_) boxSum_ += v;
            boxSinceRecompute_ = 0;
        }
        const float smooth = static_cast<float>(boxSum_ / lookahead_);

        // 4. Release: follow decreases immediately, recover slowly.
        if (smooth < gain_)
            gain_ = smooth;
        else
            gain_ = static_cast<float>(releaseCoef_ * gain_ + (1.0 - releaseCoef_) * smooth);
        gain_ = std::min(gain_, smooth);

        // 5. Delay audio and apply gain; final safety clamp at the ceiling.
        float* d = &delay_[static_cast<size_t>(delayPos_) * channels_];
        for (int c = 0; c < channels_; ++c) {
            const float delayed = d[c];
            d[c] = frame[c];
            float y = delayed * gain_;
            frame[c] = std::clamp(y, -ceiling_, ceiling_);
        }
        delayPos_ = (delayPos_ + 1) % delayLength_;
        grMax = std::max(grMax, -linToDb(gain_));
    }
    lastGrDb_ = -grMax;
}

}  // namespace sc
