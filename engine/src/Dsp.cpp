// SoundComfort - basic DSP building blocks.
// Copyright (c) icscodesings. All rights reserved.
#include "soundcomfort/Dsp.h"

namespace sc {

namespace {
BiquadCoeffs normalize(double b0, double b1, double b2, double a0, double a1, double a2) {
    BiquadCoeffs c;
    c.b0 = b0 / a0;
    c.b1 = b1 / a0;
    c.b2 = b2 / a0;
    c.a1 = a1 / a0;
    c.a2 = a2 / a0;
    return c;
}
double clampFreq(double fs, double f) { return std::clamp(f, 1.0, fs * 0.49); }
}  // namespace

BiquadCoeffs makeLowpass(double fs, double f, double q) {
    const double w0 = 2.0 * kPi * clampFreq(fs, f) / fs;
    const double cw = std::cos(w0), alpha = std::sin(w0) / (2.0 * q);
    return normalize((1 - cw) / 2, 1 - cw, (1 - cw) / 2, 1 + alpha, -2 * cw, 1 - alpha);
}

BiquadCoeffs makeHighpass(double fs, double f, double q) {
    const double w0 = 2.0 * kPi * clampFreq(fs, f) / fs;
    const double cw = std::cos(w0), alpha = std::sin(w0) / (2.0 * q);
    return normalize((1 + cw) / 2, -(1 + cw), (1 + cw) / 2, 1 + alpha, -2 * cw, 1 - alpha);
}

BiquadCoeffs makePeaking(double fs, double f, double q, double gainDb) {
    const double A = std::pow(10.0, gainDb / 40.0);
    const double w0 = 2.0 * kPi * clampFreq(fs, f) / fs;
    const double cw = std::cos(w0), alpha = std::sin(w0) / (2.0 * q);
    return normalize(1 + alpha * A, -2 * cw, 1 - alpha * A, 1 + alpha / A, -2 * cw, 1 - alpha / A);
}

BiquadCoeffs makeLowShelf(double fs, double f, double gainDb) {
    const double A = std::pow(10.0, gainDb / 40.0);
    const double w0 = 2.0 * kPi * clampFreq(fs, f) / fs;
    const double cw = std::cos(w0), sw = std::sin(w0);
    const double alpha = sw / 2.0 * std::sqrt(2.0);  // shelf slope S = 1
    const double sq = 2.0 * std::sqrt(A) * alpha;
    return normalize(A * ((A + 1) - (A - 1) * cw + sq), 2 * A * ((A - 1) - (A + 1) * cw),
                     A * ((A + 1) - (A - 1) * cw - sq), (A + 1) + (A - 1) * cw + sq,
                     -2 * ((A - 1) + (A + 1) * cw), (A + 1) + (A - 1) * cw - sq);
}

BiquadCoeffs makeHighShelf(double fs, double f, double gainDb) {
    const double A = std::pow(10.0, gainDb / 40.0);
    const double w0 = 2.0 * kPi * clampFreq(fs, f) / fs;
    const double cw = std::cos(w0), sw = std::sin(w0);
    const double alpha = sw / 2.0 * std::sqrt(2.0);
    const double sq = 2.0 * std::sqrt(A) * alpha;
    return normalize(A * ((A + 1) + (A - 1) * cw + sq), -2 * A * ((A - 1) + (A + 1) * cw),
                     A * ((A + 1) + (A - 1) * cw - sq), (A + 1) - (A - 1) * cw + sq,
                     2 * ((A - 1) - (A + 1) * cw), (A + 1) - (A - 1) * cw - sq);
}

// Same analog prototypes used by the reference implementation libebur128,
// re-derived with the bilinear transform for the actual sample rate.
BiquadCoeffs makeKShelf(double fs) {
    const double f0 = 1681.974450955533;
    const double G = 3.999843853973347;
    const double Q = 0.7071752369554196;
    const double K = std::tan(kPi * f0 / fs);
    const double Vh = std::pow(10.0, G / 20.0);
    const double Vb = std::pow(Vh, 0.4996667741545416);
    const double a0 = 1.0 + K / Q + K * K;
    BiquadCoeffs c;
    c.b0 = (Vh + Vb * K / Q + K * K) / a0;
    c.b1 = 2.0 * (K * K - Vh) / a0;
    c.b2 = (Vh - Vb * K / Q + K * K) / a0;
    c.a1 = 2.0 * (K * K - 1.0) / a0;
    c.a2 = (1.0 - K / Q + K * K) / a0;
    return c;
}

BiquadCoeffs makeKHighpass(double fs) {
    const double f0 = 38.13547087602444;
    const double Q = 0.5003270373238773;
    const double K = std::tan(kPi * f0 / fs);
    const double a0 = 1.0 + K / Q + K * K;
    BiquadCoeffs c;
    c.b0 = 1.0;
    c.b1 = -2.0;
    c.b2 = 1.0;
    c.a1 = 2.0 * (K * K - 1.0) / a0;
    c.a2 = (1.0 - K / Q + K * K) / a0;
    return c;
}

double channelWeight(int channel, int channelCount) {
    if (channelCount >= 6) {
        if (channel == 3) return 0.0;      // LFE
        if (channel >= 4) return 1.41;     // surrounds (+1.5 dB)
    }
    return 1.0;
}

}  // namespace sc
