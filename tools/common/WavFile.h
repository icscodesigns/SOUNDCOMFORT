// SoundComfort - minimal WAV reader/writer for tools and tests (PCM 16/24/32, float 32).
// Copyright (c) icscodesings. All rights reserved.
#pragma once

#include <cstdint>
#include <cstring>
#include <fstream>
#include <string>
#include <vector>

namespace sc::tools {

struct Audio {
    int sampleRate = 48000;
    int channels = 2;
    std::vector<float> samples;  // interleaved
    size_t frames() const { return channels ? samples.size() / channels : 0; }
};

inline bool readWav(const std::string& path, Audio& out, std::string& error) {
    std::ifstream f(path, std::ios::binary);
    if (!f) { error = "cannot open " + path; return false; }
    std::vector<char> data((std::istreambuf_iterator<char>(f)), std::istreambuf_iterator<char>());
    auto u16 = [&](size_t o) { uint16_t v; std::memcpy(&v, &data[o], 2); return v; };
    auto u32 = [&](size_t o) { uint32_t v; std::memcpy(&v, &data[o], 4); return v; };
    if (data.size() < 12 || std::memcmp(&data[0], "RIFF", 4) || std::memcmp(&data[8], "WAVE", 4)) {
        error = "not a RIFF/WAVE file";
        return false;
    }
    int format = 0, bits = 0;
    size_t pos = 12;
    const char* pcm = nullptr;
    size_t pcmBytes = 0;
    while (pos + 8 <= data.size()) {
        const uint32_t size = u32(pos + 4);
        const size_t body = pos + 8;
        if (!std::memcmp(&data[pos], "fmt ", 4)) {
            format = u16(body);
            out.channels = u16(body + 2);
            out.sampleRate = static_cast<int>(u32(body + 4));
            bits = u16(body + 14);
            if (format == 0xFFFE && size >= 40) format = u16(body + 24);  // extensible subformat
        } else if (!std::memcmp(&data[pos], "data", 4)) {
            pcm = &data[body];
            pcmBytes = std::min<size_t>(size, data.size() - body);
        }
        pos = body + size + (size & 1);
    }
    if (!pcm || out.channels <= 0) { error = "missing fmt or data chunk"; return false; }
    const int bytes = bits / 8;
    const size_t n = pcmBytes / bytes;
    out.samples.resize(n);
    for (size_t i = 0; i < n; ++i) {
        const unsigned char* p = reinterpret_cast<const unsigned char*>(pcm + i * bytes);
        float v = 0;
        if (format == 3 && bits == 32) {
            std::memcpy(&v, p, 4);
        } else if (format == 1 && bits == 16) {
            int16_t s; std::memcpy(&s, p, 2); v = s / 32768.0f;
        } else if (format == 1 && bits == 24) {
            int32_t s = (p[0] << 8) | (p[1] << 16) | (p[2] << 24); v = (s >> 8) / 8388608.0f;
        } else if (format == 1 && bits == 32) {
            int32_t s; std::memcpy(&s, p, 4); v = s / 2147483648.0f;
        } else {
            error = "unsupported sample format";
            return false;
        }
        out.samples[i] = v;
    }
    return true;
}

inline bool writeWavFloat(const std::string& path, const Audio& a) {
    std::ofstream f(path, std::ios::binary);
    if (!f) return false;
    auto w32 = [&](uint32_t v) { f.write(reinterpret_cast<const char*>(&v), 4); };
    auto w16 = [&](uint16_t v) { f.write(reinterpret_cast<const char*>(&v), 2); };
    const uint32_t dataBytes = static_cast<uint32_t>(a.samples.size() * 4);
    f.write("RIFF", 4); w32(36 + dataBytes); f.write("WAVE", 4);
    f.write("fmt ", 4); w32(16); w16(3); w16(static_cast<uint16_t>(a.channels));
    w32(static_cast<uint32_t>(a.sampleRate)); w32(static_cast<uint32_t>(a.sampleRate * a.channels * 4));
    w16(static_cast<uint16_t>(a.channels * 4)); w16(32);
    f.write("data", 4); w32(dataBytes);
    f.write(reinterpret_cast<const char*>(a.samples.data()), dataBytes);
    return static_cast<bool>(f);
}

}  // namespace sc::tools
