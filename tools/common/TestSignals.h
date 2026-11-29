// SoundComfort - synthetic test material (dialogue, whisper, explosions, music).
// Copyright (c) icscodesings. All rights reserved.
//
// These signals are not meant to sound realistic; they reproduce the properties
// the processing reacts to (spectral balance, syllabic rhythm, transients and
// loudness), so results are deterministic and need no copyrighted material.
#pragma once

#include <cmath>
#include <cstdint>
#include <string>
#include <vector>

#include "soundcomfort/Dsp.h"
#include "soundcomfort/LoudnessMeter.h"
#include "WavFile.h"

namespace sc::tools {

class Rng {
public:
    explicit Rng(uint32_t seed) : s_(seed ? seed : 1) {}
    float uniform() {  // [0, 1)
        s_ ^= s_ << 13; s_ ^= s_ >> 17; s_ ^= s_ << 5;
        return (s_ & 0xFFFFFF) / 16777216.0f;
    }
    float bipolar() { return uniform() * 2.0f - 1.0f; }
private:
    uint32_t s_;
};

// Integrated loudness of an interleaved buffer.
inline double measureLufs(const std::vector<float>& x, int fs, int ch) {
    LoudnessMeter m;
    m.prepare(fs, ch, true);
    m.process(x.data(), static_cast<int>(x.size() / ch));
    return m.integratedLufs();
}

inline void scaleToLufs(std::vector<float>& x, int fs, int ch, double lufs) {
    const double now = measureLufs(x, fs, ch);
    if (now <= -100) return;
    const float g = static_cast<float>(std::pow(10.0, (lufs - now) / 20.0));
    for (float& v : x) v *= g;
}

inline std::vector<float> monoToChannels(const std::vector<float>& mono, int ch, bool centerOnly) {
    std::vector<float> out(mono.size() * ch, 0.0f);
    for (size_t i = 0; i < mono.size(); ++i)
        for (int c = 0; c < ch; ++c) {
            if (ch >= 3 && centerOnly) out[i * ch + c] = c == 2 ? mono[i] : 0.0f;
            else if (ch >= 6 && c == 3) out[i * ch + c] = 0.0f;
            else out[i * ch + c] = mono[i];
        }
    return out;
}

// Voiced speech-like signal: glottal harmonics shaped by moving formants with a
// 4-5 Hz syllabic envelope, word pauses and short fricatives.
inline std::vector<float> speechMono(int fs, double seconds, uint32_t seed, bool whisper = false) {
    Rng rng(seed);
    const size_t n = static_cast<size_t>(seconds * fs);
    std::vector<float> out(n, 0.0f);
    const double vowels[5][3] = {{730, 1090, 2440}, {270, 2290, 3010}, {300, 870, 2240}, {530, 1840, 2480}, {570, 840, 2410}};
    Biquad f1, f2, f3, fric;
    fric.c = makeHighpass(fs, 4000, 0.7);
    double phase = 0;
    size_t i = 0;
    while (i < n) {
        // A word: 2-4 syllables, then a pause.
        const int syl = 2 + static_cast<int>(rng.uniform() * 3);
        for (int s = 0; s < syl && i < n; ++s) {
            const auto& v = vowels[static_cast<int>(rng.uniform() * 5) % 5];
            f1.c = makePeaking(fs, v[0], 4.0, 18);
            f2.c = makePeaking(fs, v[1], 5.0, 15);
            f3.c = makePeaking(fs, v[2], 6.0, 12);
            const size_t len = static_cast<size_t>((0.16 + 0.08 * rng.uniform()) * fs);
            const size_t fricLen = static_cast<size_t>(0.03 * fs);
            const double f0 = 105 + 40 * rng.uniform();
            for (size_t k = 0; k < len && i < n; ++k, ++i) {
                const double t = static_cast<double>(k) / len;
                const double env = std::sin(kPi * t);
                double src;
                if (whisper) {
                    src = rng.bipolar() * 0.3;
                } else {
                    phase += (f0 * (1.0 + 0.05 * std::sin(2 * kPi * 5 * i / fs))) / fs;
                    phase -= std::floor(phase);
                    src = 0;
                    for (int h = 1; h <= 30; ++h) src += std::sin(2 * kPi * h * phase) / h;
                    src *= 0.2;
                }
                double y = f3.process(f2.process(f1.process(src)));
                if (k < fricLen) y += fric.process(rng.bipolar()) * 0.25 * (1.0 - static_cast<double>(k) / fricLen);
                out[i] = static_cast<float>(y * env);
            }
        }
        i += static_cast<size_t>((0.15 + 0.25 * rng.uniform()) * fs);  // pause between words
    }
    return out;
}

// Explosion / action hit: low-passed noise with a fast attack and long decay plus a sub thump.
inline std::vector<float> explosionMono(int fs, double seconds, uint32_t seed) {
    Rng rng(seed);
    const size_t n = static_cast<size_t>(seconds * fs);
    std::vector<float> out(n, 0.0f);
    Biquad lp1, lp2;
    lp1.c = makeLowpass(fs, 900, 0.7);
    lp2.c = makeLowpass(fs, 900, 0.7);
    const size_t hits = 1 + static_cast<size_t>(seconds / 1.5);
    for (size_t h = 0; h < hits; ++h) {
        const size_t start = static_cast<size_t>(h * 1.5 * fs);
        for (size_t k = start; k < n; ++k) {
            const double t = static_cast<double>(k - start) / fs;
            const double env = std::min(1.0, t / 0.005) * std::exp(-t / 0.45);
            if (t > 0.01 && env < 1e-4) break;
            const double thump = std::sin(2 * kPi * 48 * t) * std::exp(-t / 0.25);
            out[k] += static_cast<float>((lp2.process(lp1.process(rng.bipolar())) * 2.0 + thump) * env);
        }
    }
    return out;
}

// Sustained music: slowly changing chords with harmonics and a soft pulse.
inline std::vector<float> musicMono(int fs, double seconds) {
    const size_t n = static_cast<size_t>(seconds * fs);
    std::vector<float> out(n, 0.0f);
    const double chords[4][3] = {{261.6, 329.6, 392.0}, {220.0, 261.6, 329.6}, {174.6, 220.0, 261.6}, {196.0, 246.9, 293.7}};
    for (size_t i = 0; i < n; ++i) {
        const double t = static_cast<double>(i) / fs;
        const auto& c = chords[static_cast<int>(t / 2.0) % 4];
        double y = 0;
        for (double f : c)
            for (int h = 1; h <= 4; ++h) y += std::sin(2 * kPi * f * h * t) / (h * h);
        y += 0.6 * std::sin(2 * kPi * c[0] / 2 * t);  // bass
        y *= 0.85 + 0.15 * std::cos(2 * kPi * 2.0 * t);  // gentle pulse
        out[i] = static_cast<float>(y * 0.1);
    }
    return out;
}

struct Segment {
    std::string label;
    size_t startFrame = 0, frames = 0;
    double inputLufs = 0;
};

// A typical film sequence: quiet dialogue, action, music, whispered dialogue.
inline Audio makeFilmScene(int fs, int ch, std::vector<Segment>& segments) {
    struct Spec { std::string label; double seconds; double lufs; int kind; };
    const Spec spec[] = {
        {"dialogo", 8, -31, 0},  {"explosion", 4, -12, 1}, {"dialogo", 8, -31, 0},
        {"musica", 6, -20, 2},   {"susurro", 6, -38, 3},   {"accion", 5, -14, 1},
        {"dialogo", 8, -30, 0},
    };
    Audio a;
    a.sampleRate = fs;
    a.channels = ch;
    uint32_t seed = 11;
    for (const auto& s : spec) {
        std::vector<float> mono;
        bool centerOnly = false;
        switch (s.kind) {
            case 0: mono = speechMono(fs, s.seconds, seed++); centerOnly = true; break;
            case 1: mono = explosionMono(fs, s.seconds, seed++); break;
            case 2: mono = musicMono(fs, s.seconds); break;
            default: mono = speechMono(fs, s.seconds, seed++, true); centerOnly = true; break;
        }
        std::vector<float> seg = monoToChannels(mono, ch, centerOnly);
        scaleToLufs(seg, fs, ch, s.lufs);
        Segment g;
        g.label = s.label;
        g.startFrame = a.frames();
        g.frames = mono.size();
        g.inputLufs = s.lufs;
        segments.push_back(g);
        a.samples.insert(a.samples.end(), seg.begin(), seg.end());
    }
    return a;
}

}  // namespace sc::tools
