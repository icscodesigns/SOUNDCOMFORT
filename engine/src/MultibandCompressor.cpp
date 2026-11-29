// SoundComfort - 3-band dynamics processor.
// Copyright (c) icscodesings. All rights reserved.
#include "soundcomfort/MultibandCompressor.h"

#include <algorithm>
#include <cmath>

namespace sc {

namespace {
constexpr double kButterQ = 0.70710678118654752;
}

void MultibandCompressor::prepare(double sampleRate, int channels, float lowCrossHz, float highCrossHz) {
    sampleRate_ = sampleRate;
    channels_ = std::max(1, channels);
    auto init = [&](std::vector<Biquad>& v, const BiquadCoeffs& c) {
        v.assign(channels_, Biquad{});
        for (auto& b : v) b.c = c;
    };
    const BiquadCoeffs lp1 = makeLowpass(sampleRate, lowCrossHz, kButterQ);
    const BiquadCoeffs hp1 = makeHighpass(sampleRate, lowCrossHz, kButterQ);
    const BiquadCoeffs lp2 = makeLowpass(sampleRate, highCrossHz, kButterQ);
    const BiquadCoeffs hp2 = makeHighpass(sampleRate, highCrossHz, kButterQ);
    init(lp1a_, lp1);
    init(lp1b_, lp1);
    init(hp1a_, hp1);
    init(hp1b_, hp1);
    init(lp2a_, lp2);
    init(lp2b_, lp2);
    init(hp2a_, hp2);
    init(hp2b_, hp2);
    init(apLa_, lp2);
    init(apLb_, lp2);
    init(apHa_, hp2);
    init(apHb_, hp2);
    bandBuf_.assign(static_cast<size_t>(kBands) * channels_, 0.0f);
    for (int b = 0; b < kBands; ++b) setBand(b, bands_[b].s);
    reset();
}

void MultibandCompressor::reset() {
    for (auto* v : {&lp1a_, &lp1b_, &hp1a_, &hp1b_, &lp2a_, &lp2b_, &hp2a_, &hp2b_, &apLa_, &apLb_, &apHa_, &apHb_})
        for (auto& b : *v) b.reset();
    for (auto& b : bands_) {
        b.power = 0;
        b.gainDb = 0;
    }
    lastReductionDb_ = lastUpwardDb_ = 0;
}

void MultibandCompressor::setBand(int band, const BandSettings& s) {
    if (band < 0 || band >= kBands) return;
    BandState& b = bands_[band];
    b.s = s;
    b.s.ratio = std::max(1.0f, s.ratio);
    b.s.kneeDb = std::max(0.0f, s.kneeDb);
    b.rmsCoef = onePoleCoef(sampleRate_, s.rmsSec);
    b.attackCoef = onePoleCoef(sampleRate_, s.attackSec);
    b.releaseCoef = onePoleCoef(sampleRate_, s.releaseSec);
}

float MultibandCompressor::gainComputer(const BandSettings& s, double x) const {
    // Downward, soft knee.
    double g = 0;
    const double T = s.thresholdDb, W = s.kneeDb, slope = 1.0 / s.ratio - 1.0;
    if (W > 0 && std::abs(x - T) <= W / 2) {
        const double d = x - T + W / 2;
        g = slope * d * d / (2 * W);
    } else if (x > T + W / 2) {
        g = slope * (x - T);
    }
    // Gentle upward compression for quiet passages (never on noise floor).
    if (s.upMaxDb > 0 && x < s.upThresholdDb && x > s.upFloorDb) {
        const double fade = std::min(1.0, (x - s.upFloorDb) / 10.0);  // fade in above the floor
        g += std::min<double>(s.upMaxDb, (s.upThresholdDb - x) * 0.5) * fade;
    }
    return static_cast<float>(g);
}

void MultibandCompressor::process(float* x, int frames) {
    float minGr = 0, maxUp = 0;
    for (int i = 0; i < frames; ++i) {
        float* frame = x + static_cast<size_t>(i) * channels_;
        double peakPow[kBands] = {0, 0, 0};  // summed over channels
        for (int c = 0; c < channels_; ++c) {
            const double in = frame[c];
            const double low0 = lp1b_[c].process(lp1a_[c].process(in));
            const double rest = hp1b_[c].process(hp1a_[c].process(in));
            const double mid = lp2b_[c].process(lp2a_[c].process(rest));
            const double high = hp2b_[c].process(hp2a_[c].process(rest));
            // Low band through the LR4 allpass of crossover 2 to stay in phase with mid + high.
            const double low = apLb_[c].process(apLa_[c].process(low0)) + apHb_[c].process(apHa_[c].process(low0));
            float* bb = &bandBuf_[static_cast<size_t>(c) * kBands];
            bb[0] = static_cast<float>(low);
            bb[1] = static_cast<float>(mid);
            bb[2] = static_cast<float>(high);
            // Summed channel power: band levels read on the same scale as LUFS for any layout.
            peakPow[0] += low * low;
            peakPow[1] += mid * mid;
            peakPow[2] += high * high;
        }
        float gains[kBands];
        for (int b = 0; b < kBands; ++b) {
            BandState& st = bands_[b];
            // Power envelope: fast rise (attack-ish), RMS-style fall.
            st.power = st.rmsCoef * st.power + (1 - st.rmsCoef) * peakPow[b];
            // Mean-square level of the band summed over channels (dB, LUFS-like scale).
            const double levelDb = powerToDb(st.power + 1e-20);
            const double target = gainComputer(st.s, levelDb);
            const double coef = target < st.gainDb ? st.attackCoef : st.releaseCoef;
            st.gainDb = coef * st.gainDb + (1 - coef) * target;
            gains[b] = dbToLin(static_cast<float>(st.gainDb));
            minGr = std::min(minGr, static_cast<float>(std::min(0.0, st.gainDb)));
            maxUp = std::max(maxUp, static_cast<float>(std::max(0.0, st.gainDb)));
        }
        for (int c = 0; c < channels_; ++c) {
            const float* bb = &bandBuf_[static_cast<size_t>(c) * kBands];
            frame[c] = bb[0] * gains[0] + bb[1] * gains[1] + bb[2] * gains[2];
        }
    }
    lastReductionDb_ = minGr;
    lastUpwardDb_ = maxUp;
}

}  // namespace sc
