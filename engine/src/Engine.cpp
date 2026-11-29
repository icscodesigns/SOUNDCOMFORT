// SoundComfort - complete real-time processing chain.
// Copyright (c) icscodesings. All rights reserved.
#include "soundcomfort/Engine.h"

#include <algorithm>
#include <cmath>
#include <cstring>

#if defined(__SSE__) || defined(_M_X64) || defined(_M_IX86_FP)
#include <xmmintrin.h>
#define SC_HAS_SSE 1
#endif

namespace sc {

namespace {

// Flush denormals to zero while processing, restoring the caller's state afterwards.
struct DenormalGuard {
#ifdef SC_HAS_SSE
    unsigned int saved = _mm_getcsr();
    DenormalGuard() { _mm_setcsr(saved | 0x8040); }
    ~DenormalGuard() { _mm_setcsr(saved); }
#endif
};

float clampf(float v, float lo, float hi) { return std::isfinite(v) ? std::clamp(v, lo, hi) : lo; }

}  // namespace

Params profileParams(Profile p) {
    Params q;
    switch (p) {
        case Profile::ClearDialogue:
            q.targetLufs = -20; q.intensity = 0.8f; q.compression = 0.45f; q.dialog = 0.9f; q.ceilingDb = -1;
            q.maxBoostDb = 29; q.riseSpeed = 0.6f;
            break;
        case Profile::NightLowVolume:
            q.targetLufs = -26; q.intensity = 1.0f; q.compression = 0.9f; q.dialog = 0.7f; q.ceilingDb = -3;
            q.maxBoostDb = 32;
            break;
        case Profile::Music:
            q.targetLufs = -18; q.intensity = 0.4f; q.compression = 0.1f; q.dialog = 0.0f; q.ceilingDb = -1;
            q.maxBoostDb = 24; q.riseSpeed = 0.4f;
            break;
        case Profile::VolumeCap:
            // Maximum level: nothing louder than the comfort level, quiet parts keep their dynamics
            // (only lifted up to ~6 dB so that soft dialogue is not lost).
            q.targetLufs = -20; q.intensity = 0.4f; q.compression = 0.6f; q.dialog = 0.5f; q.ceilingDb = -1;
            q.capMode = true; q.maxBoostDb = 6;
            break;
        case Profile::CinemaBalanced:
        case Profile::Custom:
        default:
            q.targetLufs = -20; q.intensity = 0.7f; q.compression = 0.5f; q.dialog = 0.5f; q.ceilingDb = -1;
            break;
    }
    return q;
}

void Engine::prepare(double sampleRate, int channels, int /*maxBlockFrames*/) {
    sampleRate_ = sampleRate > 1000 ? sampleRate : 48000;
    channels_ = std::clamp(channels, 1, 16);
    chunk_ = std::max(16, static_cast<int>(std::lround(sampleRate_ / 100.0)));

    inMeter_.prepare(sampleRate_, channels_);
    outMeter_.prepare(sampleRate_, channels_);
    vad_.prepare(sampleRate_);
    comp_.prepare(sampleRate_, channels_);
    limiter_.prepare(sampleRate_, channels_);

    presence_.assign(channels_, Biquad{});
    lowShelf_.assign(channels_, Biquad{});
    dryDelay_.assign(static_cast<size_t>(limiter_.latency()) * channels_, 0.0f);
    dry_.assign(static_cast<size_t>(chunk_) * channels_, 0.0f);
    compressorDirty_ = true;
    reset();
}

void Engine::reset() {
    inMeter_.reset();
    outMeter_.reset();
    vad_.reset();
    comp_.reset();
    limiter_.reset();
    for (auto& b : presence_) { b.c = BiquadCoeffs{}; b.reset(); }
    for (auto& b : lowShelf_) { b.c = BiquadCoeffs{}; b.reset(); }
    midPresence_.c = BiquadCoeffs{};
    midPresence_.reset();
    levelerTargetDb_ = levelerGainDb_ = 0;
    compAvgDb_ = 0;
    fastPower_ = 0;
    compStepMinDb_ = 0;
    burstActive_ = false;
    voicePower_ = 0;
    secondsSinceVoice_ = 1e9;
    voiceStep_ = false;
    rejectedVoiceSteps_ = 0;
    dialogVoice_ = 0;
    presenceDb_ = lowDuckDb_ = centerDb_ = 0;
    outGain_ = dbToLin(params_.outputGainDb);
    bypassMix_ = params_.enabled ? 0.0f : 1.0f;
    dryGain_ = dbToLin(params_.bypassGainDb);
    std::fill(dryDelay_.begin(), dryDelay_.end(), 0.0f);
    dryPos_ = 0;
    meters_ = Meters{};
}

void Engine::setParams(const Params& p) {
    Params q = p;
    q.targetLufs = clampf(p.targetLufs, -30.0f, -12.0f);
    q.intensity = clampf(p.intensity, 0.0f, 1.0f);
    q.compression = clampf(p.compression, 0.0f, 1.0f);
    q.dialog = clampf(p.dialog, 0.0f, 1.0f);
    q.ceilingDb = clampf(p.ceilingDb, -6.0f, -1.0f);
    q.outputGainDb = clampf(p.outputGainDb, -60.0f, 6.0f);
    q.bypassGainDb = clampf(p.bypassGainDb, -24.0f, 24.0f);
    q.maxBoostDb = clampf(p.maxBoostDb, 0.0f, 32.0f);
    q.riseSpeed = clampf(p.riseSpeed, 0.0f, 1.0f);
    vad_.setSensitivity(q.riseSpeed);
    if (q.targetLufs != lastTarget_ || q.compression != lastCompression_) compressorDirty_ = true;
    params_ = q;
}

void Engine::updateCompressorSettings() {
    const float c = params_.compression, T = params_.targetLufs;
    BandSettings low, mid, high;
    low.thresholdDb = T + 6 - 9 * c;
    low.ratio = 1.5f + 2.5f * c;
    low.attackSec = 0.010f; low.releaseSec = 0.25f; low.rmsSec = 0.030f;
    mid.thresholdDb = T + 9 - 8 * c;
    mid.ratio = 1.2f + 1.8f * c;
    mid.attackSec = 0.005f; mid.releaseSec = 0.15f; mid.rmsSec = 0.015f;
    mid.upThresholdDb = T - 15; mid.upMaxDb = 6 * c; mid.upFloorDb = T - 42;
    high.thresholdDb = T + 7 - 8 * c;
    high.ratio = 1.2f + 1.8f * c;
    high.attackSec = 0.002f; high.releaseSec = 0.10f; high.rmsSec = 0.005f;
    comp_.setBand(0, low);
    comp_.setBand(1, mid);
    comp_.setBand(2, high);
    lastTarget_ = T;
    lastCompression_ = c;
    compressorDirty_ = false;
}

bool Engine::dialogueRecent() const {
    if (voiceStep_) return true;
    if (voicePower_ <= 0 || secondsSinceVoice_ > 1.5) return false;
    // A loud sound right after speech is not dialogue.
    return inMeter_.momentaryLufs() < LoudnessMeter::powerToLufs(voicePower_) + 6.0;
}

void Engine::updateLeveler() {
    const double shortL = inMeter_.shortTermLufs();
    const double momL = inMeter_.momentaryLufs();
    if (shortL < -65.0 && momL < -65.0) return;  // silence: hold the current gain
    if (params_.capMode) {
        updateCap(shortL, momL);
        return;
    }

    // Dialogue counts as present during short gaps between words too (the detector dips
    // between syllables); otherwise the reference falls back to the 3 s loudness, which
    // still remembers the previous loud scene and pulls the voice down again.
    const bool voiceNow = dialogueRecent();
    // Without dialogue: follow the 3 s loudness, reacting faster to sudden loud scenes.
    double measured = std::max(shortL, momL - 4.0);
    // Faster rise: when the scene gets quieter, trust the 400 ms loudness sooner than the 3 s
    // one (which still remembers the previous loud scene). Pauses are still held below.
    const double quick = std::max(0.0, 2.0 * (params_.riseSpeed - 0.5)) * 0.6;
    if (quick > 0 && momL < shortL && momL > shortL - 12.0) measured = shortL + quick * (momL - shortL);
    if (params_.dialog > 0 && voiceNow && voicePower_ > 0) {
        // With dialogue: anchor on the dialogue loudness only, so that explosions just
        // before a line of dialogue do not keep the voice quiet afterwards.
        // Right after a loud scene the 3 s loudness is still high: then trust the voice alone.
        const double voiceL = LoudnessMeter::powerToLufs(voicePower_);
        const double w = shortL > voiceL + 10.0 ? 1.0 : 0.5 + 0.5 * params_.dialog;
        measured = (1 - w) * measured + w * LoudnessMeter::powerToLufs(voicePower_);
    }
    // Fraction of the loudness error that is corrected: 50 % at intensity 0, 100 % at 1.
    // Dialogue is always corrected strongly: it is the reference the user listens for.
    double k = 0.8 + 0.2 * params_.intensity;
    if (voiceNow) k = std::max(k, 0.9 + 0.1 * static_cast<double>(params_.dialog));
    // Real films played at low app volume measured -48/-50 LUFS in quiet scenes: allow up to ~+30 dB.
    const double maxUp = params_.maxBoostDb, maxDown = 24.0;
    double g = std::clamp(k * (params_.targetLufs - measured), -maxDown, maxUp);
    // Pause protection: never raise the gain in a gap between sounds (unless someone speaks).
    const bool pause = momL < -62.0 || (!voiceNow && momL < shortL - 12.0);

    // Make-up for the compressor: it shrinks loud moments inside a scene, which leaves the
    // scene as a whole a few dB under the comfort level (a real log showed -22/-23 LUFS with
    // "too quiet" marks while the compressor averaged -2 dB). Give most of it back.
    g -= 0.8 * compAvgDb_;
    g = std::min(g, maxUp);  // the user's limit on how much anything is raised
    if (pause && g > levelerTargetDb_) g = levelerTargetDb_;

    // Burst ceiling: a sudden loud sound in a quiet, strongly lifted scene must not come out
    // far above the comfort level (the same log showed 400 ms bursts at -9/-12 LUFS).
    const double margin = 8.0 - 5.0 * params_.intensity;
    const double burstLimit = params_.targetLufs + margin - momL;
    burstActive_ = g > burstLimit;
    if (burstActive_) g = burstLimit;
    levelerTargetDb_ = g;
}

// Volume cap: the comfort level is a ceiling, not a target. Anything whose 400 ms loudness
// goes over it is pulled down quickly; everything below keeps its natural dynamics, except
// for a limited lift (intensity) of very quiet passages towards 4 LU under the ceiling.
void Engine::updateCap(double shortL, double momL) {
    const double cap = params_.targetLufs;
    const double loud = std::max(shortL, momL);
    double g = 0.0;
    if (loud > cap) {
        g = std::max(-30.0, cap - loud);
    } else {
        const double maxLift = std::min(15.0 * params_.intensity, static_cast<double>(params_.maxBoostDb));
        const double lift = std::clamp(0.6 * ((cap - 4.0) - shortL), 0.0, maxLift);
        // The lift may never push the loudest recent sound over the ceiling.
        g = std::min(lift, cap - loud);
        const bool pause = momL < -62.0 || momL < shortL - 12.0;
        if (pause && g > levelerTargetDb_) g = std::min(levelerTargetDb_, cap - loud);
    }
    levelerTargetDb_ = g;
}

void Engine::updateDialogFilters(float voice) {
    dialogVoice_ += (voice - dialogVoice_) * 0.2f;
    const float d = params_.dialog, v = dialogVoice_;
    const bool surround = channels_ >= 3;
    const float presence = surround ? 2.0f * d * v : 4.0f * d * v;
    const float duck = -3.0f * d * v;
    const float center = surround ? 6.0f * d * (0.4f + 0.6f * v) : 0.0f;
    if (std::abs(presence - presenceDb_) > 0.05f || presence == 0.0f) {
        presenceDb_ = presence;
        const BiquadCoeffs c = makePeaking(sampleRate_, 2500.0, 0.9, presenceDb_);
        midPresence_.c = c;
        for (auto& b : presence_) b.c = c;
    }
    if (std::abs(duck - lowDuckDb_) > 0.05f || duck == 0.0f) {
        lowDuckDb_ = duck;
        const BiquadCoeffs c = makeLowShelf(sampleRate_, 150.0, lowDuckDb_);
        for (auto& b : lowShelf_) b.c = c;
    }
    centerDb_ = center;
    meters_.dialogBoostDb = surround ? centerDb_ : presenceDb_;
}

void Engine::applyDialog(float* x, int frames) {
    if (params_.dialog <= 0.0f && presenceDb_ == 0.0f && lowDuckDb_ == 0.0f) return;
    const int ch = channels_;
    if (ch == 1) {
        for (int i = 0; i < frames; ++i) x[i] = static_cast<float>(lowShelf_[0].process(presence_[0].process(x[i])));
        return;
    }
    if (ch == 2) {
        for (int i = 0; i < frames; ++i) {
            float* f = x + 2 * static_cast<size_t>(i);
            const double m = 0.5 * (f[0] + f[1]), s = 0.5 * (f[0] - f[1]);
            const double m2 = midPresence_.process(m);
            f[0] = static_cast<float>(lowShelf_[0].process(m2 + s));
            f[1] = static_cast<float>(lowShelf_[1].process(m2 - s));
        }
        return;
    }
    const float cg = dbToLin(centerDb_);
    for (int i = 0; i < frames; ++i) {
        float* f = x + static_cast<size_t>(i) * ch;
        for (int c = 0; c < ch; ++c) {
            if (c == 2)
                f[c] = static_cast<float>(presence_[c].process(f[c])) * cg;
            else if (!(ch >= 6 && c == 3))
                f[c] = static_cast<float>(lowShelf_[c].process(f[c]));
        }
    }
}

void Engine::process(float* x, int frames) {
    DenormalGuard guard;
    int done = 0;
    while (done < frames) {
        const int n = std::min(chunk_, frames - done);
        processChunk(x + static_cast<size_t>(done) * channels_, n);
        done += n;
    }
}

void Engine::processChunk(float* x, int n) {
    const int ch = channels_;
    const size_t count = static_cast<size_t>(n) * ch;
    if (compressorDirty_) updateCompressorSettings();
    std::memcpy(dry_.data(), x, count * sizeof(float));

    // 1. Analysis of the original signal.
    float inPeak = 0;
    double chunkPower = 0;
    for (size_t k = 0; k < count; ++k) {
        inPeak = std::max(inPeak, std::abs(x[k]));
        chunkPower += static_cast<double>(x[k]) * x[k];
    }
    chunkPower /= static_cast<double>(count) / ch;  // sum over channels, like the loudness meter
    for (int i = 0; i < n; ++i) {
        const float* f = x + static_cast<size_t>(i) * ch;
        float mono;
        if (ch == 1) mono = f[0];
        else if (ch == 2) mono = 0.5f * (f[0] + f[1]);
        else mono = f[2] + 0.25f * (f[0] + f[1]);
        vad_.push(mono);
    }
    if (inMeter_.process(x, n)) {
        const double stepPower = inMeter_.lastStepPower();
        const double stepL = LoudnessMeter::powerToLufs(stepPower);
        const double voiceL = LoudnessMeter::powerToLufs(voicePower_);
        // A step only counts as dialogue if the detector says so and it is not far louder
        // than recent dialogue (an explosion under a line of dialogue is not the voice level).
        const bool vadOn = vad_.active() && stepL > -60.0;
        voiceStep_ = vadOn && (voicePower_ <= 0 || stepL < voiceL + 8.0);
        // Speech that stays far louder than the stored dialogue level for 0.8 s is a new
        // scene (for example a whisper followed by normal dialogue): re-anchor on it.
        rejectedVoiceSteps_ = (vadOn && !voiceStep_) ? rejectedVoiceSteps_ + 1 : 0;
        if (rejectedVoiceSteps_ >= 8) {
            voiceStep_ = true;
            voicePower_ = 0;
            rejectedVoiceSteps_ = 0;
        }
        if (voiceStep_) {
            // Smoothed in dB (not power) so that the dialogue level drops as fast as it rises:
            // after a loud scene the voice reference must follow quiet speech within ~1 s.
            // A voice that returns after a long pause starts from its own level.
            if (voicePower_ <= 0 || secondsSinceVoice_ > 2.0) {
                voicePower_ = stepPower;
            } else {
                const double a = onePoleCoef(10.0, 0.8);
                voicePower_ = std::pow(10.0, (a * std::log10(voicePower_) + (1 - a) * std::log10(stepPower)));
            }
            secondsSinceVoice_ = 0;
        } else {
            secondsSinceVoice_ += 0.1;
        }
        // Average compressor reduction over ~3 s (dB, <= 0), used as make-up gain by the leveler.
        compAvgDb_ += (std::min(0.0f, compStepMinDb_) - compAvgDb_) * 0.033;
        compStepMinDb_ = 0.0f;
        updateLeveler();
    }

    // Fast burst guard (every 10 ms): the 400 ms meter needs up to half a second to see a
    // sudden hit, which a strongly lifted quiet scene then plays 10-15 dB too loud (seen in a
    // real log). A 30 ms envelope pulls the gain down at once when that happens.
    {
        const double a = std::exp(-(n / sampleRate_) / (chunkPower > fastPower_ ? 0.01 : 0.3));
        fastPower_ = a * fastPower_ + (1 - a) * chunkPower;
        const double fastL = LoudnessMeter::powerToLufs(fastPower_);
        const double allowed = params_.targetLufs + (params_.capMode ? 7.0 : 11.0 - 5.0 * params_.intensity);
        if (params_.enabled && fastL > -50.0 && fastL + levelerGainDb_ > allowed &&
            (params_.capMode || levelerGainDb_ > 0.0)) {
            // Outside the volume cap it only takes back the lift of a quiet scene: loud scenes
            // keep being handled by the slow leveler, compressor and limiter.
            const double g = params_.capMode ? allowed - fastL : std::max(0.0, allowed - fastL);
            if (g < levelerTargetDb_) levelerTargetDb_ = g;
            burstActive_ = true;
        }
    }

    // 2. Leveler: smooth the gain in dB and ramp it linearly over the chunk.
    const double dt = n / sampleRate_;
    const double diff = levelerTargetDb_ - levelerGainDb_;
    const bool down = diff < 0;
    // Recover faster when dialogue is present so that speech after an action scene comes back quickly.
    const bool voice = dialogueRecent();
    // Rise speed: 0.5 = 1.5 s / 7 dB/s without dialogue, 0.5 s / 12 dB/s with it; x4 slower..x2 faster.
    const double rs = params_.riseSpeed - 0.5;
    const double upTau = std::pow(4.0, -rs), upRate = std::pow(2.5, 2.0 * rs);
    double tau = down ? 0.6 : (voice ? 0.5 : 1.5) * upTau;
    double maxRate = down ? 15.0 : (voice ? 12.0 : 7.0) * upRate;  // dB per second
    if (params_.capMode || (down && burstActive_)) {
        // A ceiling must react fast to loud scenes and come back slowly afterwards.
        tau = down ? (burstActive_ ? 0.02 : 0.08) : 1.5;
        maxRate = down ? (burstActive_ ? 200.0 : 60.0) : 6.0;
    }
    double step = diff * (1.0 - std::exp(-dt / tau));
    step = std::clamp(step, -maxRate * dt, maxRate * dt);
    const float g0 = dbToLin(static_cast<float>(levelerGainDb_));
    levelerGainDb_ += step;
    const float g1 = dbToLin(static_cast<float>(levelerGainDb_));
    for (int i = 0; i < n; ++i) {
        const float g = g0 + (g1 - g0) * (static_cast<float>(i + 1) / n);
        float* f = x + static_cast<size_t>(i) * ch;
        for (int c = 0; c < ch; ++c) f[c] *= g;
    }

    // 3. Dynamics, 4. dialogue.
    comp_.process(x, n);
    compStepMinDb_ = std::min(compStepMinDb_, comp_.lastReductionDb());
    updateDialogFilters(vad_.probability());
    applyDialog(x, n);

    // 5. Output gain (ramped), 6. limiter.
    const float targetOut = params_.outputGainDb <= -59.9f ? 0.0f : dbToLin(params_.outputGainDb);
    const float o0 = outGain_;
    for (int i = 0; i < n; ++i) {
        const float g = o0 + (targetOut - o0) * (static_cast<float>(i + 1) / n);
        float* f = x + static_cast<size_t>(i) * ch;
        for (int c = 0; c < ch; ++c) f[c] *= g;
    }
    outGain_ = targetOut;
    limiter_.setCeilingDb(params_.peakProtection ? params_.ceilingDb : -0.1f);
    limiter_.process(x, n);

    // 7. Dry path delayed by the same latency, then crossfade for bypass.
    const int L = limiter_.latency();
    for (int i = 0; i < n; ++i) {
        float* d = &dryDelay_[static_cast<size_t>(dryPos_) * ch];
        float* f = &dry_[static_cast<size_t>(i) * ch];
        for (int c = 0; c < ch; ++c) std::swap(d[c], f[c]);
        dryPos_ = (dryPos_ + 1) % L;
    }
    // Gain on the original (A/B at matched loudness), ramped to avoid clicks.
    const float dryTarget = dbToLin(params_.bypassGainDb);
    if (dryTarget != 1.0f || dryGain_ != 1.0f) {
        const float d0 = dryGain_;
        for (int i = 0; i < n; ++i) {
            const float g = d0 + (dryTarget - d0) * (static_cast<float>(i + 1) / n);
            float* f = &dry_[static_cast<size_t>(i) * ch];
            for (int c = 0; c < ch; ++c) f[c] *= g;
        }
        dryGain_ = dryTarget;
    }
    const float mixTarget = params_.enabled ? 0.0f : 1.0f;
    const float mixStep = static_cast<float>(1.0 / (0.05 * sampleRate_));
    bool finite = true;
    for (int i = 0; i < n; ++i) {
        if (bypassMix_ < mixTarget) bypassMix_ = std::min(mixTarget, bypassMix_ + mixStep);
        else if (bypassMix_ > mixTarget) bypassMix_ = std::max(mixTarget, bypassMix_ - mixStep);
        float* f = x + static_cast<size_t>(i) * ch;
        const float* d = &dry_[static_cast<size_t>(i) * ch];
        for (int c = 0; c < ch; ++c) {
            if (bypassMix_ >= 1.0f) f[c] = d[c];  // exact original when fully bypassed
            else if (bypassMix_ > 0.0f) f[c] = f[c] + bypassMix_ * (d[c] - f[c]);
            if (!std::isfinite(f[c])) finite = false;
        }
    }
    if (!finite) {
        // Never let invalid samples reach the speakers: pass the original audio and start fresh.
        std::memcpy(x, dry_.data(), count * sizeof(float));
        inMeter_.reset(); vad_.reset(); comp_.reset(); limiter_.reset();
        levelerTargetDb_ = levelerGainDb_ = 0;
    }

    // 8. Meters.
    float outPeak = 0;
    for (size_t k = 0; k < count; ++k) outPeak = std::max(outPeak, std::abs(x[k]));
    outMeter_.process(x, n);
    meters_.inputMomentaryLufs = static_cast<float>(inMeter_.momentaryLufs());
    meters_.inputShortTermLufs = static_cast<float>(inMeter_.shortTermLufs());
    meters_.outputMomentaryLufs = static_cast<float>(outMeter_.momentaryLufs());
    meters_.outputShortTermLufs = static_cast<float>(outMeter_.shortTermLufs());
    meters_.levelerGainDb = static_cast<float>(levelerGainDb_);
    meters_.compressorGainDb = comp_.lastReductionDb();
    meters_.upwardGainDb = comp_.lastUpwardDb();
    meters_.limiterGainDb = limiter_.lastGainReductionDb();
    meters_.voiceProbability = vad_.probability();
    meters_.inputPeakDb = linToDb(inPeak);
    meters_.outputPeakDb = linToDb(outPeak);
    meters_.bypassMix = bypassMix_;
}

}  // namespace sc
