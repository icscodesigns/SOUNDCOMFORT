// SoundComfort - lightweight speech (dialogue) detector.
// Copyright (c) icscodesings. All rights reserved.
#include "soundcomfort/VoiceDetector.h"

#include <cmath>

namespace sc {

namespace {
constexpr double kFrameRate = 100.0;  // analysis frames per second
}

void VoiceDetector::prepare(double sampleRate) {
    sampleRate_ = sampleRate;
    frameLength_ = std::max(1, static_cast<int>(std::lround(sampleRate / kFrameRate)));
    bandHp_.c = makeHighpass(sampleRate, 300.0, 0.707);
    bandLp_.c = makeLowpass(sampleRate, 3400.0, 0.707);
    fullHp_.c = makeHighpass(sampleRate, 60.0, 0.707);
    lowLp_.c = makeLowpass(sampleRate, 200.0, 0.707);
    reset();
}

void VoiceDetector::reset() {
    bandHp_.reset();
    bandLp_.reset();
    fullHp_.reset();
    lowLp_.reset();
    eBand_ = eFull_ = eLow_ = 0;
    framePos_ = 0;
    modFast_ = modSlow_ = modEnergy_ = ratioSmooth_ = lowSmooth_ = 0;
    primed_ = false;
    prob_ = 0;
    active_ = false;
    hangover_ = 0;
}

void VoiceDetector::analyzeFrame() {
    const double n = framePos_;
    const double band = eBand_ / n, full = eFull_ / n, low = eLow_ / n;
    eBand_ = eFull_ = eLow_ = 0;
    framePos_ = 0;

    const double bandDb = powerToDb(band);
    const double ratio = band / (full + 1e-12);
    const double lowRatio = low / (full + 1e-12);

    if (!primed_) {
        modFast_ = modSlow_ = bandDb;
        ratioSmooth_ = ratio;
        lowSmooth_ = lowRatio;
        primed_ = true;
    }
    // Band-pass the band level trajectory: ~10 Hz low-pass minus ~2 Hz low-pass.
    const double aFast = onePoleCoef(kFrameRate, 1.0 / (2 * kPi * 10.0));
    const double aSlow = onePoleCoef(kFrameRate, 1.0 / (2 * kPi * 2.0));
    modFast_ = aFast * modFast_ + (1 - aFast) * bandDb;
    modSlow_ = aSlow * modSlow_ + (1 - aSlow) * bandDb;
    const double m = modFast_ - modSlow_;
    const double aMod = onePoleCoef(kFrameRate, 0.4);
    modEnergy_ = aMod * modEnergy_ + (1 - aMod) * m * m;
    const double aRatio = onePoleCoef(kFrameRate, 0.25);
    ratioSmooth_ = aRatio * ratioSmooth_ + (1 - aRatio) * ratio;
    const double aLow = onePoleCoef(kFrameRate, 0.08);
    lowSmooth_ = aLow * lowSmooth_ + (1 - aLow) * lowRatio;

    const double modDb = std::sqrt(modEnergy_);  // RMS syllabic swing in dB
    double score = 0.0;
    score += 5.0 * (ratioSmooth_ - 0.45);         // speech energy sits in 300-3400 Hz
    score += 0.9 * (modDb - 3.5);                 // syllabic fluctuation
    score -= 8.0 * std::max(0.0, lowSmooth_ - 0.3);  // rumble / explosions
    double p = 1.0 / (1.0 + std::exp(-score));
    if (bandDb < -65.0) p = 0.0;  // near silence

    const double a = p > prob_ ? onePoleCoef(kFrameRate, 0.05) : onePoleCoef(kFrameRate, 0.3);
    prob_ = static_cast<float>(a * prob_ + (1 - a) * p);

    if (prob_ > onThreshold_) {
        active_ = true;
        hangover_ = 30;  // 300 ms
    } else if (prob_ < offThreshold_) {
        if (hangover_ > 0)
            --hangover_;
        else
            active_ = false;
    }
}

}  // namespace sc
