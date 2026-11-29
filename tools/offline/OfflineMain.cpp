// SoundComfort - offline processor and report (phase 0 prototype).
// Copyright (c) icscodesings. All rights reserved.
//
//   sc_offline input.wav output.wav [--profile cine|dialogos|noche|musica] [--target -20]
//              [--intensity 0.7] [--compression 0.5] [--dialog 0.5]
//   sc_offline --demo <folder>      writes a synthetic film scene, original and processed
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <string>
#include <vector>

#include "TestSignals.h"
#include "WavFile.h"
#include "soundcomfort/Engine.h"

using namespace sc;
using namespace sc::tools;

namespace {

struct Report {
    double integrated, range, peakDb;
};

Report analyze(const Audio& a) {
    LoudnessMeter m;
    m.prepare(a.sampleRate, a.channels, true);
    m.process(a.samples.data(), static_cast<int>(a.frames()));
    float peak = 0;
    for (float v : a.samples) peak = std::max(peak, std::abs(v));
    return {m.integratedLufs(), m.loudnessRange(), linToDb(peak)};
}

Audio process(const Audio& in, const Params& p) {
    Engine e;
    e.prepare(in.sampleRate, in.channels, 480);
    e.setParams(p);
    Audio out = in;
    const int block = 480;
    for (size_t pos = 0; pos < out.frames(); pos += block) {
        const int n = static_cast<int>(std::min<size_t>(block, out.frames() - pos));
        e.process(out.samples.data() + pos * out.channels, n);
    }
    return out;
}

void printReport(const char* name, const Report& r) {
    std::printf("  %-10s integrado %6.1f LUFS | rango (LRA) %5.1f LU | pico %6.1f dBFS\n", name, r.integrated, r.range,
                r.peakDb);
}

Profile parseProfile(const std::string& s) {
    if (s == "dialogos") return Profile::ClearDialogue;
    if (s == "noche") return Profile::NightLowVolume;
    if (s == "musica") return Profile::Music;
    return Profile::CinemaBalanced;
}

}  // namespace

int main(int argc, char** argv) {
    if (argc >= 3 && std::string(argv[1]) == "--demo") {
        const std::string dir = argv[2];
        std::vector<Segment> segs;
        Audio scene = makeFilmScene(48000, 2, segs);
        writeWavFloat(dir + "/escena_original.wav", scene);
        for (auto [name, prof] : {std::pair{"cine", Profile::CinemaBalanced}, std::pair{"dialogos", Profile::ClearDialogue},
                                  std::pair{"noche", Profile::NightLowVolume}, std::pair{"musica", Profile::Music}}) {
            Audio out = process(scene, profileParams(prof));
            writeWavFloat(dir + "/escena_" + name + ".wav", out);
            std::printf("Perfil %s\n", name);
            printReport("original", analyze(scene));
            printReport("procesado", analyze(out));
        }
        return 0;
    }
    if (argc < 3) {
        std::fprintf(stderr, "uso: sc_offline entrada.wav salida.wav [--profile cine|dialogos|noche|musica]\n"
                             "                [--target -20] [--intensity 0.7] [--compression 0.5] [--dialog 0.5]\n"
                             "     sc_offline --demo carpeta\n");
        return 2;
    }
    Params p = profileParams(Profile::CinemaBalanced);
    for (int i = 3; i + 1 < argc; i += 2) {
        const std::string k = argv[i];
        const double v = std::atof(argv[i + 1]);
        if (k == "--profile") p = profileParams(parseProfile(argv[i + 1]));
        else if (k == "--target") p.targetLufs = static_cast<float>(v);
        else if (k == "--intensity") p.intensity = static_cast<float>(v);
        else if (k == "--compression") p.compression = static_cast<float>(v);
        else if (k == "--dialog") p.dialog = static_cast<float>(v);
    }
    Audio in;
    std::string err;
    if (!readWav(argv[1], in, err)) {
        std::fprintf(stderr, "error: %s\n", err.c_str());
        return 1;
    }
    Audio out = process(in, p);
    if (!writeWavFloat(argv[2], out)) {
        std::fprintf(stderr, "error: no se pudo escribir %s\n", argv[2]);
        return 1;
    }
    std::printf("%s (%d Hz, %d canales, %.1f s)\n", argv[1], in.sampleRate, in.channels,
                static_cast<double>(in.frames()) / in.sampleRate);
    printReport("original", analyze(in));
    printReport("procesado", analyze(out));
    return 0;
}
