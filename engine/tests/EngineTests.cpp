// SoundComfort - engine test suite (no external dependencies).
// Copyright (c) icscodesings. All rights reserved.
#include <chrono>
#include <cmath>
#include <cstdio>
#include <functional>
#include <string>
#include <vector>

#include "../../tools/common/TestSignals.h"
#include "soundcomfort/Engine.h"

using namespace sc;
using namespace sc::tools;

namespace {

int g_failures = 0;
int g_checks = 0;

#define CHECK(cond, ...)                                                   \
    do {                                                                   \
        ++g_checks;                                                        \
        if (!(cond)) {                                                     \
            ++g_failures;                                                  \
            std::printf("    FAIL %s:%d: %s | ", __FILE__, __LINE__, #cond); \
            std::printf(__VA_ARGS__);                                      \
            std::printf("\n");                                             \
        }                                                                  \
    } while (0)

struct TestCase {
    const char* name;
    std::function<void()> fn;
};
std::vector<TestCase>& registry() {
    static std::vector<TestCase> r;
    return r;
}
struct Register {
    Register(const char* n, std::function<void()> f) { registry().push_back({n, std::move(f)}); }
};
#define TEST(name) \
    static void name(); \
    static Register reg_##name(#name, name); \
    static void name()

std::vector<float> sine(int fs, int ch, double freq, double ampDb, double seconds) {
    const size_t n = static_cast<size_t>(fs * seconds);
    std::vector<float> x(n * ch);
    const double a = std::pow(10.0, ampDb / 20.0);
    for (size_t i = 0; i < n; ++i)
        for (int c = 0; c < ch; ++c) x[i * ch + c] = static_cast<float>(a * std::sin(2 * kPi * freq * i / fs));
    return x;
}

std::vector<float> noise(int fs, int ch, double seconds, double ampDb, uint32_t seed) {
    Rng r(seed);
    const size_t n = static_cast<size_t>(fs * seconds) * ch;
    std::vector<float> x(n);
    const double a = std::pow(10.0, ampDb / 20.0);
    for (auto& v : x) v = static_cast<float>(a * r.bipolar());
    return x;
}

void runEngine(Engine& e, std::vector<float>& x, int blockFrames = 441) {
    const int ch = e.channels();
    const size_t frames = x.size() / ch;
    for (size_t pos = 0; pos < frames; pos += blockFrames) {
        const int n = static_cast<int>(std::min<size_t>(blockFrames, frames - pos));
        e.process(x.data() + pos * ch, n);
    }
}

// 8x oversampled peak (independent of the limiter's own detector).
double truePeakDb(const std::vector<float>& x, int ch) {
    const size_t frames = x.size() / ch;
    // Windowed-sinc kernel, computed once (8 phases x 33 taps).
    static const auto kernel = [] {
        std::vector<double> h(8 * 33);
        for (int ph = 0; ph < 8; ++ph)
            for (int k = -16; k <= 16; ++k) {
                const double t = k - ph / 8.0;
                const double s = std::abs(t) < 1e-9 ? 1.0 : std::sin(kPi * t) / (kPi * t);
                h[ph * 33 + k + 16] = s * (0.5 + 0.5 * std::cos(kPi * t / 17.0));
            }
        return h;
    }();
    double peak = 0;
    for (int c = 0; c < ch; ++c)
        for (size_t i = 16; i + 16 < frames; ++i)
            for (int ph = 0; ph < 8; ++ph) {
                const double* h = &kernel[ph * 33];
                double acc = 0;
                for (int k = -16; k <= 16; ++k) acc += x[(i + k) * ch + c] * h[k + 16];
                peak = std::max(peak, std::abs(acc));
            }
    return 20 * std::log10(std::max(peak, 1e-12));
}

std::vector<float> slice(const std::vector<float>& x, int ch, size_t start, size_t frames) {
    return std::vector<float>(x.begin() + start * ch, x.begin() + (start + frames) * ch);
}

}  // namespace

// ---------------------------------------------------------------------------
// Loudness meter

TEST(meter_sine_matches_bs1770_reference) {
    // A 997 Hz stereo sine with -23 dBFS peak reads -23 LUFS (EBU Tech 3341 test 1 style).
    for (int fs : {44100, 48000, 96000, 192000}) {
        auto x = sine(fs, 2, 997, -23, 5);
        LoudnessMeter m;
        m.prepare(fs, 2, true);
        m.process(x.data(), static_cast<int>(x.size() / 2));
        CHECK(std::abs(m.integratedLufs() + 23.0) < 0.1, "fs=%d integrated=%.3f", fs, m.integratedLufs());
        CHECK(std::abs(m.shortTermLufs() + 23.0) < 0.1, "fs=%d short=%.3f", fs, m.shortTermLufs());
        CHECK(std::abs(m.momentaryLufs() + 23.0) < 0.1, "fs=%d momentary=%.3f", fs, m.momentaryLufs());
    }
}

TEST(meter_lfe_excluded_and_surround_weighted) {
    const int fs = 48000;
    auto x = sine(fs, 6, 997, -20, 3);
    for (size_t i = 0; i < x.size() / 6; ++i) {
        for (int c = 0; c < 6; ++c)
            if (c != 3 && c != 4) x[i * 6 + c] = 0;  // only LFE (3) and left surround (4)
    }
    LoudnessMeter m;
    m.prepare(fs, 6, true);
    m.process(x.data(), static_cast<int>(x.size() / 6));
    // Only the surround counts: mono sine -20 dBFS peak = -23.01 LUFS, +1.5 dB weight.
    CHECK(std::abs(m.integratedLufs() - (-23.01 + 1.49)) < 0.15, "got %.3f", m.integratedLufs());
}

TEST(meter_gating_ignores_silence) {
    const int fs = 48000;
    auto x = sine(fs, 2, 997, -23, 4);
    std::vector<float> silence(static_cast<size_t>(fs * 6) * 2, 0.0f);
    x.insert(x.end(), silence.begin(), silence.end());
    LoudnessMeter m;
    m.prepare(fs, 2, true);
    m.process(x.data(), static_cast<int>(x.size() / 2));
    CHECK(std::abs(m.integratedLufs() + 23.0) < 0.2, "got %.3f", m.integratedLufs());
}

// ---------------------------------------------------------------------------
// Limiter

TEST(limiter_never_exceeds_ceiling_true_peak) {
    const int fs = 48000;
    for (float ceiling : {-1.0f, -3.0f, -6.0f}) {
        auto x = noise(fs, 2, 3, 0, 3);  // full-scale noise
        auto s = sine(fs, 2, 11025.5, 6, 3);  // +6 dBFS high tone: strong inter-sample peaks
        for (size_t i = 0; i < x.size(); ++i) x[i] = 0.5f * x[i] + s[i];
        Limiter l;
        l.prepare(fs, 2);
        l.setCeilingDb(ceiling);
        l.process(x.data(), static_cast<int>(x.size() / 2));
        float samplePeak = 0;
        for (float v : x) samplePeak = std::max(samplePeak, std::abs(v));
        const double tp = truePeakDb(slice(x, 2, 1000, 20000), 2);
        CHECK(linToDb(samplePeak) <= ceiling + 0.001f, "ceiling %.1f sample peak %.3f", ceiling, linToDb(samplePeak));
        CHECK(tp <= ceiling + 0.5, "ceiling %.1f true peak %.3f", ceiling, tp);
    }
}

TEST(limiter_transparent_below_ceiling_with_exact_latency) {
    const int fs = 48000;
    auto x = sine(fs, 2, 440, -12, 1);
    auto y = x;
    Limiter l;
    l.prepare(fs, 2);
    l.setCeilingDb(-1);
    l.process(y.data(), static_cast<int>(y.size() / 2));
    const int lat = l.latency();
    double maxErr = 0;
    for (size_t i = lat; i < x.size() / 2; ++i) maxErr = std::max(maxErr, double(std::abs(y[i * 2] - x[(i - lat) * 2])));
    CHECK(maxErr < 1e-6, "max error %.3g latency %d", maxErr, lat);
    CHECK(lat == 240 + 4, "latency %d", lat);
}

// ---------------------------------------------------------------------------
// Engine: bypass, latency, robustness

TEST(bypass_is_bit_transparent_with_constant_latency) {
    const int fs = 48000;
    Engine e;
    e.prepare(fs, 2, 480);
    Params p;
    p.enabled = false;
    e.setParams(p);
    e.reset();
    auto x = noise(fs, 2, 2, -10, 7);
    auto y = x;
    runEngine(e, y);
    const int lat = e.latencyFrames();
    double maxErr = 0;
    for (size_t i = lat; i < x.size() / 2; ++i)
        for (int c = 0; c < 2; ++c) maxErr = std::max(maxErr, double(std::abs(y[i * 2 + c] - x[(i - lat) * 2 + c])));
    CHECK(maxErr == 0.0, "max error %.3g", maxErr);
    CHECK(lat * 1000.0 / fs < 6.0, "latency %.2f ms", lat * 1000.0 / fs);
}

TEST(bypass_gain_matches_loudness_for_ab) {
    const int fs = 48000;
    Engine e;
    e.prepare(fs, 2, 480);
    Params p;
    p.enabled = false;
    p.bypassGainDb = -6.0f;
    e.setParams(p);
    e.reset();
    auto x = sine(fs, 2, 440, -10, 1);
    auto y = x;
    runEngine(e, y);
    const int lat = e.latencyFrames();
    double maxErr = 0;
    for (size_t i = fs / 2; i < x.size() / 2; ++i) maxErr = std::max(maxErr, double(std::abs(y[i * 2] - x[(i - lat) * 2] * dbToLin(-6.0f))));
    CHECK(maxErr < 1e-5, "max error %.3g", maxErr);
}

TEST(bypass_toggle_has_no_clicks) {
    const int fs = 48000;
    Engine e;
    e.prepare(fs, 2, 480);
    Params p = profileParams(Profile::NightLowVolume);
    e.setParams(p);
    auto x = sine(fs, 2, 200, -10, 4);
    // Toggle every 0.5 s and look for sample-to-sample jumps larger than the sine slope allows.
    const int block = 480;
    float prev = 0, maxJump = 0;
    for (size_t pos = 0; pos < x.size() / 2; pos += block) {
        if (pos % (fs / 2) == 0) {
            p.enabled = !p.enabled;
            e.setParams(p);
        }
        e.process(x.data() + pos * 2, block);
        for (int i = 0; i < block; ++i) {
            const float v = x[(pos + i) * 2];
            if (pos + i > static_cast<size_t>(fs)) maxJump = std::max(maxJump, std::abs(v - prev));
            prev = v;
        }
    }
    // Max slope of a 200 Hz sine at amplitude <= 0.9: 2*pi*200/48000*0.9 = 0.0236.
    CHECK(maxJump < 0.03f, "max jump %.4f", maxJump);
}

TEST(silence_stays_silent_and_finite) {
    for (int ch : {1, 2, 6, 8}) {
        Engine e;
        e.prepare(48000, ch, 480);
        e.setParams(profileParams(Profile::NightLowVolume));
        std::vector<float> x(static_cast<size_t>(48000 * 5) * ch, 0.0f);
        runEngine(e, x);
        float peak = 0;
        bool finite = true;
        for (float v : x) {
            peak = std::max(peak, std::abs(v));
            finite = finite && std::isfinite(v);
        }
        CHECK(finite && peak < 1e-6f, "ch=%d peak %.3g", ch, peak);
    }
}

TEST(invalid_input_never_reaches_output) {
    Engine e;
    e.prepare(48000, 2, 480);
    auto x = noise(48000, 2, 1, -20, 9);
    x[1000] = NAN;
    x[5000] = INFINITY;
    runEngine(e, x);
    auto y = noise(48000, 2, 1, -20, 10);
    runEngine(e, y);
    bool finite = true;
    for (float v : y) finite = finite && std::isfinite(v);
    CHECK(finite, "non-finite values after recovery");
}

TEST(all_sample_rates_and_layouts_run) {
    for (int fs : {44100, 48000, 88200, 96000, 192000})
        for (int ch : {1, 2, 6, 8}) {
            Engine e;
            e.prepare(fs, ch, 1024);
            e.setParams(profileParams(Profile::CinemaBalanced));
            auto x = noise(fs, ch, 1, -15, 3);
            runEngine(e, x, 1024);
            float peak = 0;
            for (float v : x) peak = std::max(peak, std::abs(v));
            CHECK(peak <= dbToLin(-1.0f) + 1e-6f && peak > 0.001f, "fs=%d ch=%d peak %.4f", fs, ch, peak);
        }
}

TEST(odd_block_sizes_give_identical_output) {
    auto x = noise(48000, 2, 2, -15, 5);
    auto a = x, b = x;
    Engine e1, e2;
    e1.prepare(48000, 2, 2048);
    e2.prepare(48000, 2, 2048);
    runEngine(e1, a, 480);
    runEngine(e2, b, 37);
    double maxErr = 0;
    for (size_t i = 0; i < a.size(); ++i) maxErr = std::max(maxErr, double(std::abs(a[i] - b[i])));
    // Gain ramps follow the caller's blocks, so allow inaudible differences only (< -40 dBFS).
    CHECK(maxErr < 1e-2, "max diff %.3g", maxErr);
}

// ---------------------------------------------------------------------------
// Leveler and dynamics behaviour

TEST(leveler_raises_quiet_content_towards_target) {
    const int fs = 48000;
    Engine e;
    e.prepare(fs, 2, 480);
    Params p = profileParams(Profile::CinemaBalanced);
    p.intensity = 1.0f;
    p.dialog = 0;
    e.setParams(p);
    auto x = monoToChannels(musicMono(fs, 20), 2, false);
    scaleToLufs(x, fs, 2, -32);
    runEngine(e, x);
    const double out = measureLufs(slice(x, 2, fs * 12, fs * 8), fs, 2);
    CHECK(out > -24.0 && out < -16.0, "quiet -32 LUFS -> %.2f LUFS (target -20)", out);
}

TEST(leveler_and_compressor_tame_loud_content) {
    const int fs = 48000;
    Engine e;
    e.prepare(fs, 2, 480);
    e.setParams(profileParams(Profile::CinemaBalanced));
    auto x = monoToChannels(explosionMono(fs, 15, 4), 2, false);
    scaleToLufs(x, fs, 2, -10);
    runEngine(e, x);
    const double out = measureLufs(slice(x, 2, fs * 6, fs * 9), fs, 2);
    CHECK(out < -16.0, "loud -10 LUFS -> %.2f LUFS (target -20)", out);
}

TEST(silence_after_loud_does_not_pump_gain_up) {
    const int fs = 48000;
    Engine e;
    e.prepare(fs, 2, 480);
    e.setParams(profileParams(Profile::NightLowVolume));
    auto x = noise(fs, 2, 5, -6, 1);
    std::vector<float> quiet = noise(fs, 2, 10, -80, 2);  // near silence / noise floor
    x.insert(x.end(), quiet.begin(), quiet.end());
    runEngine(e, x);
    CHECK(e.meters().levelerGainDb < 1.0f, "gain rose to %.2f dB during silence", e.meters().levelerGainDb);
    const double tailPeak = linToDb([&] { float p = 0; for (size_t i = x.size() - fs * 2; i < x.size(); ++i) p = std::max(p, std::abs(x[i])); return p; }());
    CHECK(tailPeak < -60.0, "noise floor amplified to %.1f dBFS", tailPeak);
}

TEST(voice_detector_separates_speech_from_effects_and_music) {
    const int fs = 48000;
    auto measure = [&](const std::vector<float>& mono) {
        VoiceDetector v;
        v.prepare(fs);
        int on = 0, total = 0;
        for (size_t i = 0; i < mono.size(); ++i) {
            v.push(mono[i]);
            if (i > static_cast<size_t>(fs) && i % 480 == 0) {
                ++total;
                on += v.active();
            }
        }
        return total ? double(on) / total : 0.0;
    };
    const double speech = measure(speechMono(fs, 12, 3));
    const double whisper = measure(speechMono(fs, 12, 4, true));
    const double boom = measure(explosionMono(fs, 12, 5));
    const double music = measure(musicMono(fs, 12));
    std::printf("    voice active: speech %.0f%%, whisper %.0f%%, explosions %.0f%%, music %.0f%%\n", speech * 100,
                whisper * 100, boom * 100, music * 100);
    CHECK(speech > 0.7, "speech detected %.2f", speech);
    CHECK(whisper > 0.5, "whisper detected %.2f", whisper);
    CHECK(boom < 0.15, "explosions misdetected %.2f", boom);
    CHECK(music < 0.15, "music misdetected %.2f", music);
}

TEST(dialogue_priority_boosts_center_channel) {
    const int fs = 48000;
    auto run = [&](float dialog) {
        Engine e;
        e.prepare(fs, 6, 480);
        Params p = profileParams(Profile::CinemaBalanced);
        p.dialog = dialog;
        p.intensity = 0;  // isolate the enhancer
        p.compression = 0;
        e.setParams(p);
        auto x = monoToChannels(speechMono(fs, 10, 8), 6, true);
        scaleToLufs(x, fs, 6, -24);
        runEngine(e, x);
        double c = 0;
        for (size_t i = fs * 5; i < x.size() / 6; ++i) c += x[i * 6 + 2] * x[i * 6 + 2];
        return 10 * std::log10(c);
    };
    const double boost = run(1.0f) - run(0.0f);
    CHECK(boost > 3.0 && boost < 7.0, "center boost %.2f dB", boost);
}

// ---------------------------------------------------------------------------
// The product promise: dialogue and action end up close to each other.

TEST(film_scene_dialogue_and_action_converge) {
    for (int ch : {2, 6}) {
        const int fs = 48000;
        std::vector<Segment> segs;
        Audio a = makeFilmScene(fs, ch, segs);
        Engine e;
        e.prepare(fs, ch, 480);
        e.setParams(profileParams(Profile::CinemaBalanced));
        runEngine(e, a.samples);
        const int lat = e.latencyFrames();
        double inMin = 1e9, inMax = -1e9, outMin = 1e9, outMax = -1e9;
        double dialogOut = 0;
        int dialogN = 0;
        for (const auto& s : segs) {
            // Skip the first second of each segment (transition), compensate latency.
            const size_t start = s.startFrame + fs + lat;
            const size_t len = s.frames - fs - lat;
            const double out = measureLufs(slice(a.samples, ch, start, len), fs, ch);
            std::printf("    ch=%d %-9s in %6.1f LUFS -> out %6.1f LUFS\n", ch, s.label.c_str(), s.inputLufs, out);
            inMin = std::min(inMin, s.inputLufs);
            inMax = std::max(inMax, s.inputLufs);
            outMin = std::min(outMin, out);
            outMax = std::max(outMax, out);
            if (s.label == "dialogo") { dialogOut += out; ++dialogN; }
        }
        dialogOut /= dialogN;
        std::printf("    ch=%d spread in %.1f LU -> out %.1f LU, dialogue at %.1f LUFS\n", ch, inMax - inMin,
                    outMax - outMin, dialogOut);
        CHECK(outMax - outMin < 4.5, "ch=%d output spread %.1f LU", ch, outMax - outMin);
        CHECK(std::abs(dialogOut - (-20.0)) < 4.0, "ch=%d dialogue at %.1f LUFS", ch, dialogOut);
        CHECK(truePeakDb(a.samples, ch) <= -0.5, "ch=%d true peak over ceiling", ch);
    }
}

// Iván's case: a loud action scene followed by quiet dialogue. The voice must come back to
// the comfort level within a few seconds instead of staying quiet for the whole scene.
TEST(dialogue_after_action_recovers_quickly) {
    const int fs = 48000, ch = 2;
    auto action = monoToChannels(explosionMono(fs, 15, 3), ch, false);
    scaleToLufs(action, fs, ch, -14);
    auto talk = monoToChannels(speechMono(fs, 20, 5), ch, true);
    scaleToLufs(talk, fs, ch, -36);
    std::vector<float> x = action;
    x.insert(x.end(), talk.begin(), talk.end());
    Engine e;
    e.prepare(fs, ch, 480);
    e.setParams(profileParams(Profile::CinemaBalanced));
    runEngine(e, x);
    const size_t start = static_cast<size_t>(fs) * 15 + e.latencyFrames();
    const double early = measureLufs(slice(x, ch, start + fs * 2, fs * 3), fs, ch);   // 2..5 s after
    const double later = measureLufs(slice(x, ch, start + fs * 5, fs * 15), fs, ch);  // 5..20 s after
    const double act = measureLufs(slice(x, ch, fs * 5, fs * 10), fs, ch);
    std::printf("    action %.1f LUFS, dialogue 2-5 s %.1f LUFS, 5-20 s %.1f LUFS\n", act, early, later);
    CHECK(early > -24.0, "dialogue still quiet 2-5 s after the action (%.1f LUFS)", early);
    CHECK(std::abs(later - (-20.0)) < 2.0, "dialogue settles at %.1f LUFS (target -20)", later);
    CHECK(std::abs(later - act) < 4.0, "action %.1f vs dialogue %.1f LUFS", act, later);
}

// Measured on a real PC: quiet film scenes arrived at about -49 LUFS (low app volume) and the
// gain stopped at +16 dB, leaving the dialogue 10-14 dB under the comfort zone.
TEST(very_quiet_content_still_reaches_target) {
    const int fs = 48000, ch = 2;
    auto x = monoToChannels(musicMono(fs, 30), ch, false);
    scaleToLufs(x, fs, ch, -48);
    Engine e;
    e.prepare(fs, ch, 480);
    e.setParams(profileParams(Profile::CinemaBalanced));
    runEngine(e, x);
    const double out = measureLufs(slice(x, ch, fs * 15, fs * 15), fs, ch);
    std::printf("    -48 LUFS -> %.1f LUFS\n", out);
    CHECK(std::abs(out - (-20.0)) < 3.0, "very quiet content reaches %.1f LUFS (target -20)", out);
}

// "Techo de volumen" profile: the comfort level is a ceiling. Loud action is held at or under
// it, while quiet dialogue keeps its own level (only a small lift, never up to the ceiling).
TEST(volume_cap_limits_loud_scenes_and_keeps_quiet_ones) {
    const int fs = 48000, ch = 2;
    auto talk1 = monoToChannels(speechMono(fs, 10, 21), ch, true);
    scaleToLufs(talk1, fs, ch, -34);
    auto action = monoToChannels(explosionMono(fs, 10, 22), ch, false);
    scaleToLufs(action, fs, ch, -10);
    auto talk2 = monoToChannels(speechMono(fs, 10, 23), ch, true);
    scaleToLufs(talk2, fs, ch, -34);
    std::vector<float> x = talk1;
    x.insert(x.end(), action.begin(), action.end());
    x.insert(x.end(), talk2.begin(), talk2.end());
    Engine e;
    e.prepare(fs, ch, 480);
    e.setParams(profileParams(Profile::VolumeCap));
    CHECK(e.params().capMode, "profile enables the cap");
    runEngine(e, x);
    const size_t lat = e.latencyFrames();
    const double d1 = measureLufs(slice(x, ch, fs * 4 + lat, fs * 6), fs, ch);
    const double act = measureLufs(slice(x, ch, fs * 11 + lat, fs * 9), fs, ch);
    const double d2 = measureLufs(slice(x, ch, fs * 24 + lat, fs * 6), fs, ch);
    // Loudest 400 ms window of the action after the first half second.
    double worst = -200;
    for (size_t s = fs * 10 + fs / 2 + lat; s + fs * 4 / 10 < fs * 20 + lat; s += fs / 10)
        worst = std::max(worst, measureLufs(slice(x, ch, s, fs * 4 / 10), fs, ch));
    std::printf("    dialogue -34 -> %.1f, action -10 -> %.1f (loudest 400 ms %.1f), dialogue -34 -> %.1f LUFS\n", d1,
                act, worst, d2);
    CHECK(act <= -19.0, "action over the ceiling: %.1f LUFS", act);
    CHECK(worst <= -17.0, "a 400 ms burst reached %.1f LUFS (ceiling -20)", worst);
    CHECK(d1 > -34.5 && d1 < -26.0, "quiet dialogue kept natural: %.1f LUFS", d1);
    CHECK(d2 > -34.5 && d2 < -26.0, "dialogue after the action recovers to %.1f LUFS", d2);
    CHECK(truePeakDb(x, ch) <= -0.5, "true peak over the ceiling");
}

// From a real log: a quiet scene lifted by +25 dB followed by a sudden loud hit came out at
// -9 LUFS (400 ms). The burst ceiling must hold such hits near the comfort level.
TEST(sudden_hit_after_quiet_scene_is_held_down) {
    const int fs = 48000, ch = 2;
    auto quiet = monoToChannels(speechMono(fs, 15, 31, true), ch, true);
    scaleToLufs(quiet, fs, ch, -46);
    auto hit = monoToChannels(explosionMono(fs, 3, 32), ch, false);
    scaleToLufs(hit, fs, ch, -18);
    std::vector<float> x = quiet;
    x.insert(x.end(), hit.begin(), hit.end());
    Engine e;
    e.prepare(fs, ch, 480);
    e.setParams(profileParams(Profile::CinemaBalanced));
    runEngine(e, x);
    const size_t lat = e.latencyFrames();
    const double before = measureLufs(slice(x, ch, fs * 10 + lat, fs * 5), fs, ch);
    double worst = -200;
    for (size_t s = fs * 15 + fs / 2 + lat; s + fs * 4 / 10 < x.size() / ch; s += fs / 10)
        worst = std::max(worst, measureLufs(slice(x, ch, s, fs * 4 / 10), fs, ch));
    std::printf("    quiet scene -> %.1f LUFS, loudest 400 ms of the hit after 0.5 s: %.1f LUFS\n", before, worst);
    CHECK(before > -24.0, "quiet scene lifted to %.1f LUFS", before);
    CHECK(worst < -13.0, "hit came out at %.1f LUFS (target -20)", worst);
}

// ---------------------------------------------------------------------------
// Performance

// "Subida máxima": the user limits how much quiet dialogue may be raised.
TEST(max_boost_limits_how_much_quiet_dialogue_is_raised) {
    const int fs = 48000, ch = 2;
    auto talk = monoToChannels(speechMono(fs, 25, 31), ch, true);
    scaleToLufs(talk, fs, ch, -40);
    double out[2];
    const float limits[2] = {28.0f, 8.0f};
    for (int i = 0; i < 2; ++i) {
        std::vector<float> x = talk;
        Engine e;
        e.prepare(fs, ch, 480);
        Params p = profileParams(Profile::CinemaBalanced);
        p.maxBoostDb = limits[i];
        e.setParams(p);
        runEngine(e, x);
        out[i] = measureLufs(slice(x, ch, fs * 10, fs * 15), fs, ch);
    }
    std::printf("    dialogue -40 LUFS -> %.1f (max +28 dB), %.1f (max +8 dB)\n", out[0], out[1]);
    CHECK(out[0] > -24.0, "default lift reaches %.1f LUFS", out[0]);
    CHECK(out[1] < -29.0, "limited lift stays at %.1f LUFS (input -40, +8 dB max + dialogue/compression)", out[1]);
}

// "Rapidez de subida": after a loud scene, quiet dialogue comes back sooner when it is higher.
TEST(rise_speed_controls_how_fast_dialogue_comes_back) {
    const int fs = 48000, ch = 2;
    auto action = monoToChannels(explosionMono(fs, 15, 3), ch, false);
    scaleToLufs(action, fs, ch, -14);
    auto talk = monoToChannels(speechMono(fs, 15, 5), ch, true);
    scaleToLufs(talk, fs, ch, -38);
    const float speeds[3] = {0.0f, 0.5f, 1.0f};
    double early[3];
    for (int i = 0; i < 3; ++i) {
        std::vector<float> x = action;
        x.insert(x.end(), talk.begin(), talk.end());
        Engine e;
        e.prepare(fs, ch, 480);
        Params p = profileParams(Profile::CinemaBalanced);
        p.riseSpeed = speeds[i];
        e.setParams(p);
        runEngine(e, x);
        early[i] = measureLufs(slice(x, ch, static_cast<size_t>(fs) * 15 + e.latencyFrames() + fs, fs * 2), fs, ch);
    }
    std::printf("    dialogue 1-3 s after the action: slow %.1f, normal %.1f, fast %.1f LUFS\n", early[0], early[1], early[2]);
    CHECK(early[2] > early[1] + 1.0, "fast (%.1f) louder than normal (%.1f) right after the action", early[2], early[1]);
    CHECK(early[1] > early[0] + 1.0, "normal (%.1f) louder than slow (%.1f) right after the action", early[1], early[0]);
}

TEST(cpu_usage_is_low) {
    const int fs = 48000;
    Engine e;
    e.prepare(fs, 2, 480);
    e.setParams(profileParams(Profile::CinemaBalanced));
    auto x = noise(fs, 2, 60, -20, 12);
    const auto t0 = std::chrono::steady_clock::now();
    runEngine(e, x, 480);
    const double secs = std::chrono::duration<double>(std::chrono::steady_clock::now() - t0).count();
    const double load = secs / 60.0 * 100.0;
    std::printf("    60 s of stereo 48 kHz processed in %.3f s (%.2f%% of one core)\n", secs, load);
    CHECK(load < 3.0, "cpu load %.2f%%", load);
}

int main(int argc, char** argv) {
    std::setvbuf(stdout, nullptr, _IONBF, 0);  // progress is visible even when redirected
    const std::string filter = argc > 1 ? argv[1] : "";
    int run = 0;
    for (auto& t : registry()) {
        if (!filter.empty() && std::string(t.name).find(filter) == std::string::npos) continue;
        const int before = g_failures;
        std::printf("[ RUN  ] %s\n", t.name);
        t.fn();
        std::printf("[ %s ] %s\n", g_failures == before ? " OK " : "FAIL", t.name);
        ++run;
    }
    std::printf("\n%d tests, %d checks, %d failures\n", run, g_checks, g_failures);
    return g_failures ? 1 : 0;
}
