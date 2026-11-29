// SoundComfort - loads the APO DLL like the Windows audio engine does and drives it.
// Copyright (c) icscodesings. All rights reserved.
//
// Usage: sc_apo_host_test path\to\SoundComfortApo.dll
#include <windows.h>

#include <cmath>
#include <cstdio>
#include <cstring>
#include <vector>

#include "../../shared/SharedBlock.h"
#include "../src/ApoInterfaces.h"

namespace {

int g_fail = 0;
#define EXPECT(cond, ...)                                       \
    do {                                                        \
        if (!(cond)) {                                          \
            ++g_fail;                                           \
            std::printf("  FAIL line %d: %s | ", __LINE__, #cond); \
            std::printf(__VA_ARGS__);                           \
            std::printf("\n");                                  \
        } else {                                                \
            std::printf("  ok   %s\n", #cond);                  \
        }                                                       \
    } while (0)

const GUID kFloat = {0x00000003, 0x0000, 0x0010, {0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71}};
const GUID kPcm = {0x00000001, 0x0000, 0x0010, {0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71}};
const CLSID kApo = {0xdc8fce02, 0xa4b9, 0x4337, {0x9a, 0x83, 0xad, 0xca, 0x07, 0xd1, 0x0a, 0xb7}};

// Minimal IAudioMediaType like the one the audio engine passes.
class FakeMediaType : public IAudioMediaType {
public:
    FakeMediaType(GUID sub, DWORD channels, float rate, DWORD bytes) {
        fmt_.guidFormatType = sub;
        fmt_.dwSamplesPerFrame = channels;
        fmt_.dwBytesPerSampleContainer = bytes;
        fmt_.dwValidBitsPerSample = bytes * 8;
        fmt_.fFramesPerSecond = rate;
        fmt_.dwChannelMask = channels == 2 ? 3 : 0x3F;
        wf_.wFormatTag = sub == kFloat ? 3 : 1;
        wf_.nChannels = static_cast<WORD>(channels);
        wf_.nSamplesPerSec = static_cast<DWORD>(rate);
        wf_.wBitsPerSample = static_cast<WORD>(bytes * 8);
        wf_.nBlockAlign = static_cast<WORD>(channels * bytes);
        wf_.nAvgBytesPerSec = wf_.nSamplesPerSec * wf_.nBlockAlign;
    }
    STDMETHODIMP QueryInterface(REFIID riid, void** ppv) override {
        if (riid == __uuidof(IUnknown) || riid == __uuidof(IAudioMediaType)) {
            *ppv = this;
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    STDMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&refs_); }
    STDMETHODIMP_(ULONG) Release() override { return InterlockedDecrement(&refs_); }  // stack owned
    STDMETHODIMP IsCompressedFormat(BOOL* c) override { *c = FALSE; return S_OK; }
    STDMETHODIMP IsEqual(IAudioMediaType* other, DWORD* flags) override {
        UNCOMPRESSEDAUDIOFORMAT o{};
        other->GetUncompressedAudioFormat(&o);
        // Like the real engine: only format-type and format-data bits (0x2, 0x4) exist.
        *flags = std::memcmp(&o, &fmt_, sizeof(o)) == 0 ? 0x6 : 0x2;
        return S_OK;
    }
    const WAVEFORMATEX* STDMETHODCALLTYPE GetAudioFormat() override { return &wf_; }
    STDMETHODIMP GetUncompressedAudioFormat(UNCOMPRESSEDAUDIOFORMAT* u) override { *u = fmt_; return S_OK; }
    LONG refs_ = 1;

private:
    UNCOMPRESSEDAUDIOFORMAT fmt_{};
    WAVEFORMATEX wf_{};
};

double peakDb(const std::vector<float>& v) {
    float p = 0;
    for (float x : v) p = std::max(p, std::abs(x));
    return 20 * std::log10(std::max(p, 1e-9f));
}

// Minimal controlling object, like the audio engine's wrapper that aggregates every APO.
struct FakeOuter final : IUnknown {
    IUnknown* inner = nullptr;
    LONG refs = 1;
    STDMETHODIMP QueryInterface(REFIID riid, void** ppv) override {
        if (riid == __uuidof(IUnknown)) { *ppv = this; AddRef(); return S_OK; }
        return inner ? inner->QueryInterface(riid, ppv) : E_NOINTERFACE;
    }
    STDMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&refs); }
    STDMETHODIMP_(ULONG) Release() override { return InterlockedDecrement(&refs); }
};

}  // namespace

int main(int argc, char** argv) {
    const char* dll = argc > 1 ? argv[1] : "SoundComfortApo.dll";
    CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    std::printf("Cargando %s\n", dll);
    HMODULE mod = LoadLibraryA(dll);
    EXPECT(mod != nullptr, "LoadLibrary error %lu", GetLastError());
    if (!mod) return 1;
    using GetClassObjectFn = HRESULT(STDAPICALLTYPE*)(REFCLSID, REFIID, void**);
    using CanUnloadFn = HRESULT(STDAPICALLTYPE*)();
    auto getClass = reinterpret_cast<GetClassObjectFn>(reinterpret_cast<void*>(GetProcAddress(mod, "DllGetClassObject")));
    auto canUnload = reinterpret_cast<CanUnloadFn>(reinterpret_cast<void*>(GetProcAddress(mod, "DllCanUnloadNow")));
    EXPECT(getClass && canUnload && GetProcAddress(mod, "DllRegisterServer"), "missing exports");

    IClassFactory* factory = nullptr;
    EXPECT(SUCCEEDED(getClass(kApo, __uuidof(IClassFactory), reinterpret_cast<void**>(&factory))), "class factory");
    IAudioProcessingObject* apo = nullptr;
    EXPECT(SUCCEEDED(factory->CreateInstance(nullptr, __uuidof(IAudioProcessingObject), reinterpret_cast<void**>(&apo))),
           "CreateInstance");
    {
        // Aggregation, as audiodg.exe does it: only IUnknown may be requested, and interfaces
        // obtained from the inner object must delegate their reference counting to the outer.
        FakeOuter outer;
        void* bad = nullptr;
        EXPECT(factory->CreateInstance(&outer, __uuidof(IAudioProcessingObject), &bad) == CLASS_E_NOAGGREGATION,
               "aggregation asks for IUnknown only");
        EXPECT(SUCCEEDED(factory->CreateInstance(&outer, __uuidof(IUnknown), reinterpret_cast<void**>(&outer.inner))) &&
                   outer.inner,
               "aggregated CreateInstance");
        if (outer.inner) {
            IAudioProcessingObject* agg = nullptr;
            EXPECT(SUCCEEDED(outer.QueryInterface(__uuidof(IAudioProcessingObject), reinterpret_cast<void**>(&agg))),
                   "aggregated IAudioProcessingObject");
            if (agg) {
                const LONG before = outer.refs;
                agg->AddRef();
                EXPECT(outer.refs == before + 1, "aggregated AddRef goes to the outer object");
                agg->Release();
                IUnknown* back = nullptr;
                agg->QueryInterface(__uuidof(IUnknown), reinterpret_cast<void**>(&back));
                EXPECT(back == &outer, "aggregated QueryInterface(IUnknown) returns the outer object");
                if (back) back->Release();
                EXPECT(SUCCEEDED(agg->Initialize(0, nullptr)), "aggregated Initialize");
                agg->Release();
            }
            outer.inner->Release();
        }
    }
    factory->Release();
    IAudioProcessingObjectRT* rt = nullptr;
    IAudioProcessingObjectConfiguration* cfg = nullptr;
    IUnknown* sysfx = nullptr;
    EXPECT(SUCCEEDED(apo->QueryInterface(__uuidof(IAudioProcessingObjectRT), reinterpret_cast<void**>(&rt))), "RT");
    EXPECT(SUCCEEDED(apo->QueryInterface(__uuidof(IAudioProcessingObjectConfiguration), reinterpret_cast<void**>(&cfg))),
           "Configuration");
    EXPECT(SUCCEEDED(apo->QueryInterface(__uuidof(IAudioSystemEffects), reinterpret_cast<void**>(&sysfx))),
           "IAudioSystemEffects");
    if (sysfx) sysfx->Release();

    APO_REG_PROPERTIES* reg = nullptr;
    EXPECT(SUCCEEDED(apo->GetRegistrationProperties(&reg)) && reg && reg->clsid == kApo, "registration properties");
    if (reg) CoTaskMemFree(reg);
    EXPECT(SUCCEEDED(apo->Initialize(0, nullptr)), "Initialize");

    // Format negotiation.
    FakeMediaType f48(kFloat, 2, 48000, 4), pcm(kPcm, 2, 48000, 2), f44(kFloat, 2, 44100, 4), f48b(kFloat, 2, 48000, 4);
    IAudioMediaType* supported = nullptr;
    EXPECT(apo->IsInputFormatSupported(nullptr, &f48, &supported) == S_OK && supported == &f48, "float accepted");
    EXPECT(FAILED(apo->IsInputFormatSupported(nullptr, &pcm, &supported)), "PCM rejected");
    EXPECT(apo->IsOutputFormatSupported(&f48, &f44, &supported) == S_FALSE, "mismatched in/out rejected");
    if (supported) supported->Release();
    // The engine offers the same format as a different object: it must be accepted as is.
    EXPECT(apo->IsOutputFormatSupported(&f48, &f48b, &supported) == S_OK && supported == &f48b, "same format accepted");
    EXPECT(apo->IsInputFormatSupported(&f48b, &f48, &supported) == S_OK && supported == &f48, "same format accepted (input)");

    // Lock like the engine: one 10 ms input and output connection, in place.
    const UINT32 frames = 480;
    std::vector<float> buffer(frames * 2);
    APO_CONNECTION_DESCRIPTOR inD{APO_CONNECTION_BUFFER_TYPE_EXTERNAL, reinterpret_cast<UINT_PTR>(buffer.data()), frames, &f48, 0};
    APO_CONNECTION_DESCRIPTOR outD = inD;
    APO_CONNECTION_DESCRIPTOR* ins[] = {&inD};
    APO_CONNECTION_DESCRIPTOR* outs[] = {&outD};
    EXPECT(SUCCEEDED(cfg->LockForProcess(1, ins, 1, outs)), "LockForProcess");
    HNSTIME latency = 0;
    apo->GetLatency(&latency);
    std::printf("  latencia declarada: %.2f ms\n", latency / 10000.0);
    EXPECT(latency > 0 && latency < 100000, "latency %lld", static_cast<long long>(latency));

    // Shared memory (created by the APO).
    HANDLE map = OpenFileMappingW(FILE_MAP_READ | FILE_MAP_WRITE, FALSE, sc::kSharedName);
    if (!map) map = OpenFileMappingW(FILE_MAP_READ | FILE_MAP_WRITE, FALSE, sc::kSharedNameLocal);
    auto* block = map ? static_cast<sc::SharedBlock*>(MapViewOfFile(map, FILE_MAP_READ | FILE_MAP_WRITE, 0, 0, sizeof(sc::SharedBlock))) : nullptr;
    EXPECT(block && block->magic == sc::kSharedMagic, "shared block created");

    APO_CONNECTION_PROPERTY inP{reinterpret_cast<UINT_PTR>(buffer.data()), frames, BUFFER_VALID, 0};
    APO_CONNECTION_PROPERTY outP = inP;
    APO_CONNECTION_PROPERTY* inPs[] = {&inP};
    APO_CONNECTION_PROPERTY* outPs[] = {&outP};

    // 1) A loud +6 dBFS sine must come out below the -1 dBTP ceiling.
    std::vector<float> all;
    double phase = 0;
    for (int b = 0; b < 300; ++b) {
        for (UINT32 i = 0; i < frames; ++i) {
            const float v = static_cast<float>(2.0 * std::sin(phase));
            phase += 2 * 3.14159265358979 * 1000.0 / 48000.0;
            buffer[i * 2] = buffer[i * 2 + 1] = v;
        }
        inP.u32BufferFlags = BUFFER_VALID;
        rt->APOProcess(1, inPs, 1, outPs);
        all.insert(all.end(), buffer.begin(), buffer.end());
    }
    std::printf("  pico de salida: %.2f dBFS\n", peakDb(all));
    EXPECT(peakDb(all) <= -0.99, "loud input limited");
    EXPECT(outP.u32ValidFrameCount == frames && outP.u32BufferFlags == BUFFER_VALID, "output connection flags");

    // 2) Meters published to shared memory.
    if (block) {
        std::printf("  medidores: entrada %.1f LUFS, salida %.1f LUFS, ganancia %.1f dB, %u Hz, %u canales\n",
                    block->meters.inputShortTermLufs, block->meters.outputShortTermLufs, block->meters.levelerGainDb,
                    block->meters.sampleRate, block->meters.channels);
        EXPECT(block->meters.sampleRate == 48000 && block->meters.channels == 2 && block->meters.processedBlocks > 0,
               "meters published");
        EXPECT(block->activeInstances == 1, "instance count %d", block->activeInstances);

        // 3) Bypass through shared settings (as the app does): output becomes the original, delayed.
        InterlockedIncrement(reinterpret_cast<volatile LONG*>(&block->settingsSeq));
        block->settings.enabled = 0;
        InterlockedIncrement(reinterpret_cast<volatile LONG*>(&block->settingsSeq));
        std::vector<float> in, out;
        for (int b = 0; b < 50; ++b) {
            for (UINT32 i = 0; i < frames; ++i) {
                const float v = static_cast<float>(0.25 * std::sin(phase));
                phase += 2 * 3.14159265358979 * 440.0 / 48000.0;
                buffer[i * 2] = buffer[i * 2 + 1] = v;
                in.push_back(v);
            }
            rt->APOProcess(1, inPs, 1, outPs);
            for (UINT32 i = 0; i < frames; ++i) out.push_back(buffer[i * 2]);
        }
        const size_t lat = static_cast<size_t>(std::lround(latency / 10000000.0 * 48000));
        double err = 0;
        for (size_t i = 48000 / 5; i < out.size(); ++i) err = std::max(err, double(std::abs(out[i] - in[i - lat])));
        EXPECT(err < 1e-6, "bypass error %.3g (latency %zu frames)", err, lat);
    }

    // 4) Silent buffers produce silence (after the delay line drains).
    std::fill(buffer.begin(), buffer.end(), 123.0f);  // stale data that must be ignored
    inP.u32BufferFlags = BUFFER_SILENT;
    for (int b = 0; b < 5; ++b) {
        std::fill(buffer.begin(), buffer.end(), 123.0f);
        rt->APOProcess(1, inPs, 1, outPs);
    }
    EXPECT(peakDb(buffer) < -100, "silent buffers stay silent (peak %.1f)", peakDb(buffer));

    EXPECT(SUCCEEDED(cfg->UnlockForProcess()), "UnlockForProcess");
    if (block) UnmapViewOfFile(block);
    if (map) CloseHandle(map);
    rt->Release();
    cfg->Release();
    apo->Release();
    EXPECT(canUnload() == S_OK, "DllCanUnloadNow after release");
    std::printf("\n%s (%d fallos)\n", g_fail ? "FALLO" : "TODO CORRECTO", g_fail);
    return g_fail ? 1 : 0;
}
