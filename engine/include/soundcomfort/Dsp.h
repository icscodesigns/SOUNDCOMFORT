// SoundComfort - basic DSP building blocks.
// Copyright (c) icscodesings. All rights reserved.
#pragma once

#include <algorithm>
#include <cmath>
#include <cstddef>

namespace sc {

constexpr double kPi = 3.14159265358979323846;
constexpr float kMinDb = -120.0f;

inline float dbToLin(float db) { return std::pow(10.0f, db * 0.05f); }
inline float linToDb(float lin) { return lin > 1e-6f ? 20.0f * std::log10(lin) : kMinDb; }
inline double powerToDb(double p) { return p > 1e-12 ? 10.0 * std::log10(p) : static_cast<double>(kMinDb); }

// Coefficient for a one-pole smoother with time constant `seconds` at rate `rate`.
inline double onePoleCoef(double rate, double seconds) {
    return seconds <= 0.0 ? 0.0 : std::exp(-1.0 / (seconds * rate));
}

struct BiquadCoeffs {
    double b0 = 1, b1 = 0, b2 = 0, a1 = 0, a2 = 0;
};

// Transposed direct form II biquad in double precision.
struct Biquad {
    BiquadCoeffs c;
    double z1 = 0, z2 = 0;

    inline double process(double x) {
        const double y = c.b0 * x + z1;
        z1 = c.b1 * x - c.a1 * y + z2;
        z2 = c.b2 * x - c.a2 * y;
        return y;
    }
    void reset() { z1 = z2 = 0; }
};

// RBJ audio EQ cookbook designs.
BiquadCoeffs makeLowpass(double fs, double f, double q);
BiquadCoeffs makeHighpass(double fs, double f, double q);
BiquadCoeffs makePeaking(double fs, double f, double q, double gainDb);
BiquadCoeffs makeLowShelf(double fs, double f, double gainDb);
BiquadCoeffs makeHighShelf(double fs, double f, double gainDb);

// ITU-R BS.1770 K-weighting stages (pre-filter shelf + RLB high-pass) for any rate.
BiquadCoeffs makeKShelf(double fs);
BiquadCoeffs makeKHighpass(double fs);

// BS.1770 channel weight for a WAVEFORMATEXTENSIBLE ordered layout
// (FL FR FC LFE BL BR SL SR). LFE is excluded, surrounds get +1.5 dB.
double channelWeight(int channel, int channelCount);

}  // namespace sc
