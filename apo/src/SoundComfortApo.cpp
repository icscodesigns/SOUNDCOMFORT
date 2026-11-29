// SoundComfort - system effect APO that runs the engine inside audiodg.exe.
// Copyright (c) icscodesings. All rights reserved.
#include "SoundComfortApo.h"
#include "ApoLog.h"

#include <ks.h>
#include <ksmedia.h>

#include <cstring>
#include <new>

namespace sc {

extern volatile LONG g_objects;

namespace {
// The engine asks for dozens of interfaces per instance and creates instances on every
// stream start: only the first queries of each process are logged.
bool ShouldLogQuery() {
    static volatile LONG count = 0;
    return InterlockedIncrement(&count) <= 150;
}
const GUID kFloatSubtype = {0x00000003, 0x0000, 0x0010, {0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71}};
}

SoundComfortApo::SoundComfortApo(IUnknown* outer) : outer_(outer ? outer : &inner_) {
    inner_.self = this;
    InterlockedIncrement(&g_objects);
}
SoundComfortApo::~SoundComfortApo() { InterlockedDecrement(&g_objects); }

STDMETHODIMP SoundComfortApo::QueryInterface(REFIID riid, void** ppv) { return outer_->QueryInterface(riid, ppv); }
STDMETHODIMP_(ULONG) SoundComfortApo::AddRef() { return outer_->AddRef(); }
STDMETHODIMP_(ULONG) SoundComfortApo::Release() { return outer_->Release(); }

HRESULT SoundComfortApo::NonDelegatingQueryInterface(REFIID riid, void** ppv) {
    wchar_t iid[64] = L"";
    StringFromGUID2(riid, iid, 64);
    char a[64] = "";
    WideCharToMultiByte(CP_UTF8, 0, iid, -1, a, 64, nullptr, nullptr);
    if (!ppv) return E_POINTER;
    *ppv = nullptr;
    if (riid == __uuidof(IUnknown))
        *ppv = static_cast<IUnknown*>(&inner_);  // COM aggregation rule: IUnknown is the inner one
    else if (riid == __uuidof(IAudioProcessingObject))
        *ppv = static_cast<IAudioProcessingObject*>(this);
    else if (riid == __uuidof(IAudioProcessingObjectRT))
        *ppv = static_cast<IAudioProcessingObjectRT*>(this);
    else if (riid == __uuidof(IAudioProcessingObjectConfiguration))
        *ppv = static_cast<IAudioProcessingObjectConfiguration*>(this);
    else if (riid == __uuidof(IAudioSystemEffects))
        *ppv = static_cast<IAudioSystemEffects*>(this);
    else {
        if (ShouldLogQuery()) ApoLog("QueryInterface %s -> E_NOINTERFACE", a);
        return E_NOINTERFACE;
    }
    if (ShouldLogQuery()) ApoLog("QueryInterface %s -> OK", a);
    static_cast<IUnknown*>(*ppv)->AddRef();
    return S_OK;
}

ULONG SoundComfortApo::NonDelegatingAddRef() { return InterlockedIncrement(&refs_); }

ULONG SoundComfortApo::NonDelegatingRelease() {
    const ULONG r = InterlockedDecrement(&refs_);
    if (r == 0) {
        ApoLog("APO destroyed (locked=%d, blocks=%llu)", locked_ ? 1 : 0, static_cast<unsigned long long>(blocks_));
        delete this;
    }
    return r;
}

STDMETHODIMP SoundComfortApo::Reset() {
    ApoLog("Reset");
    engine_.reset();
    return S_OK;
}

STDMETHODIMP SoundComfortApo::GetLatency(HNSTIME* pTime) {
    ApoLog("GetLatency locked=%d", locked_ ? 1 : 0);
    if (!pTime) return E_POINTER;
    *pTime = locked_ ? static_cast<HNSTIME>(engine_.latencyFrames() * 10000000.0 / sampleRate_) : 0;
    return S_OK;
}

STDMETHODIMP SoundComfortApo::GetRegistrationProperties(APO_REG_PROPERTIES** ppRegProps) {
    ApoLog("GetRegistrationProperties");
    if (!ppRegProps) return E_POINTER;
    auto* p = static_cast<APO_REG_PROPERTIES*>(CoTaskMemAlloc(sizeof(APO_REG_PROPERTIES)));
    if (!p) return E_OUTOFMEMORY;
    std::memset(p, 0, sizeof(*p));
    p->clsid = kSoundComfortApoClsid;
    p->Flags = static_cast<APO_FLAG>(APO_FLAG_INPLACE | APO_FLAG_DEFAULT);
    wcscpy_s(p->szFriendlyName, kApoFriendlyName);
    wcscpy_s(p->szCopyrightInfo, kApoCopyright);
    p->u32MajorVersion = 1;
    p->u32MinorVersion = 0;
    p->u32MinInputConnections = 1;
    p->u32MaxInputConnections = 1;
    p->u32MinOutputConnections = 1;
    p->u32MaxOutputConnections = 1;
    p->u32MaxInstances = 0xffffffff;
    p->u32NumAPOInterfaces = 1;
    p->iidAPOInterfaceList[0] = __uuidof(IAudioProcessingObject);
    *ppRegProps = p;
    return S_OK;
}

STDMETHODIMP SoundComfortApo::Initialize(UINT32 cbDataSize, BYTE*) {
    ApoLog("Initialize size=%u", cbDataSize);
    // System effect initialization data (endpoint property stores) is not needed:
    // all settings come from the shared block, identical for every device.
    return S_OK;
}

HRESULT SoundComfortApo::CheckFormat(IAudioMediaType* format) {
    if (!format) return E_POINTER;
    BOOL compressed = TRUE;
    if (FAILED(format->IsCompressedFormat(&compressed)) || compressed) return APOERR_FORMAT_NOT_SUPPORTED;
    UNCOMPRESSEDAUDIOFORMAT u{};
    if (FAILED(format->GetUncompressedAudioFormat(&u))) return APOERR_FORMAT_NOT_SUPPORTED;
    if (u.guidFormatType != kFloatSubtype || u.dwBytesPerSampleContainer != 4) return APOERR_FORMAT_NOT_SUPPORTED;
    if (u.dwSamplesPerFrame < 1 || u.dwSamplesPerFrame > 16) return APOERR_FORMAT_NOT_SUPPORTED;
    if (u.fFramesPerSecond < 8000.0f || u.fFramesPerSecond > 384000.0f) return APOERR_FORMAT_NOT_SUPPORTED;
    return S_OK;
}

static void Describe(IAudioMediaType* t, char* buf, size_t size) {
    if (!t) { std::snprintf(buf, size, "null"); return; }
    UNCOMPRESSEDAUDIOFORMAT u{};
    BOOL compressed = FALSE;
    t->IsCompressedFormat(&compressed);
    if (FAILED(t->GetUncompressedAudioFormat(&u))) { std::snprintf(buf, size, "?(compressed=%d)", compressed); return; }
    std::snprintf(buf, size, "%s %luch %lub/%lu %.0fHz mask=0x%lx", u.guidFormatType == kFloatSubtype ? "float" : "pcm",
                  u.dwSamplesPerFrame, u.dwBytesPerSampleContainer * 8, u.dwValidBitsPerSample, u.fFramesPerSecond,
                  u.dwChannelMask);
}

STDMETHODIMP SoundComfortApo::IsInputFormatSupported(IAudioMediaType* pOpposite, IAudioMediaType* pRequested,
                                                     IAudioMediaType** ppSupported) {
    const HRESULT hr = CheckInputFormat(pOpposite, pRequested, ppSupported);
    char a[128], b[128];
    Describe(pOpposite, a, sizeof(a));
    Describe(pRequested, b, sizeof(b));
    ApoLog("IsFormatSupported opposite=[%s] requested=[%s] -> 0x%08lx", a, b, static_cast<unsigned long>(hr));
    return hr;
}

HRESULT SoundComfortApo::CheckInputFormat(IAudioMediaType* pOpposite, IAudioMediaType* pRequested,
                                          IAudioMediaType** ppSupported) {
    if (!pRequested || !ppSupported) return E_POINTER;
    *ppSupported = nullptr;
    HRESULT hr = CheckFormat(pRequested);
    if (FAILED(hr)) return hr;
    if (pOpposite && pOpposite != pRequested) {
        // In-place effect: input and output must have the same sample format, rate and channels.
        // Compared field by field: IsEqual() flag sets differ between Windows versions.
        UNCOMPRESSEDAUDIOFORMAT a{}, b{};
        if (SUCCEEDED(pOpposite->GetUncompressedAudioFormat(&a)) && SUCCEEDED(pRequested->GetUncompressedAudioFormat(&b)) &&
            !(a.guidFormatType == b.guidFormatType && a.dwSamplesPerFrame == b.dwSamplesPerFrame &&
              a.dwBytesPerSampleContainer == b.dwBytesPerSampleContainer && a.fFramesPerSecond == b.fFramesPerSecond)) {
            pOpposite->AddRef();
            *ppSupported = pOpposite;
            return S_FALSE;
        }
    }
    pRequested->AddRef();
    *ppSupported = pRequested;
    return S_OK;
}

STDMETHODIMP SoundComfortApo::IsOutputFormatSupported(IAudioMediaType* pOpposite, IAudioMediaType* pRequested,
                                                      IAudioMediaType** ppSupported) {
    return IsInputFormatSupported(pOpposite, pRequested, ppSupported);
}

STDMETHODIMP SoundComfortApo::GetInputChannelCount(UINT32* pu32ChannelCount) {
    ApoLog("GetInputChannelCount -> %u", channels_);
    if (!pu32ChannelCount) return E_POINTER;
    *pu32ChannelCount = channels_;
    return S_OK;
}

STDMETHODIMP SoundComfortApo::LockForProcess(UINT32 numIn, APO_CONNECTION_DESCRIPTOR** in, UINT32 numOut,
                                             APO_CONNECTION_DESCRIPTOR** out) {
    ApoLog("LockForProcess in=%u out=%u maxFrames=%u", numIn, numOut, (numIn && in && in[0]) ? in[0]->u32MaxFrameCount : 0);
    if (locked_) return E_FAIL;
    if (numIn != 1 || numOut != 1 || !in || !out || !in[0] || !out[0]) return E_INVALIDARG;
    if (FAILED(CheckFormat(in[0]->pFormat)) || FAILED(CheckFormat(out[0]->pFormat))) return APOERR_FORMAT_NOT_SUPPORTED;
    UNCOMPRESSEDAUDIOFORMAT u{};
    if (FAILED(in[0]->pFormat->GetUncompressedAudioFormat(&u))) return E_FAIL;
    channels_ = u.dwSamplesPerFrame;
    sampleRate_ = u.fFramesPerSecond;
    try {
        engine_.prepare(sampleRate_, static_cast<int>(channels_), static_cast<int>(in[0]->u32MaxFrameCount));
    } catch (const std::bad_alloc&) {
        return E_OUTOFMEMORY;
    }
    shared_.Open();  // optional: without it the effect still runs with saved settings
    SharedSettings s = SharedMemory::DefaultSettings();
    int32_t seq = -1;
    if (!shared_.ReadSettings(s, seq)) SharedMemory::LoadSettingsFile(s);
    engine_.setParams(ParamsFromShared(s));
    engine_.reset();
    lastSettingsSeq_ = seq;
    blocks_ = 0;
    framesSinceMeters_ = 0;
    locked_ = true;
    char d[128];
    Describe(in[0]->pFormat, d, sizeof(d));
    ApoLog("LockForProcess OK [%s] shared=%d latency=%d frames", d, shared_.IsOpen() ? 1 : 0, engine_.latencyFrames());
    loggedFirstBlock_ = false;
    return S_OK;
}

STDMETHODIMP SoundComfortApo::UnlockForProcess() {
    ApoLog("UnlockForProcess blocks=%llu", static_cast<unsigned long long>(blocks_));
    if (!locked_) return E_FAIL;
    locked_ = false;
    shared_.Close();
    return S_OK;
}

Params SoundComfortApo::ParamsFromShared(const SharedSettings& s) {
    Params p;
    p.enabled = s.enabled != 0;
    p.targetLufs = s.targetLufs;
    p.intensity = s.intensity;
    p.compression = s.compression;
    p.dialog = s.dialog;
    p.peakProtection = s.peakProtection != 0;
    p.ceilingDb = s.ceilingDb;
    p.outputGainDb = s.outputGainDb;
    p.bypassGainDb = s.bypassGainDb;
    p.capMode = s.capMode == 1;
    if (s.extFlags & 1u) {
        p.maxBoostDb = s.maxBoostDb;
        p.riseSpeed = s.riseSpeed;
    }
    return p;
}

void SoundComfortApo::ApplySettingsIfChanged() {
    if (!shared_.IsOpen() || shared_.SettingsSeq() == lastSettingsSeq_) return;
    SharedSettings s;
    int32_t seq;
    if (shared_.ReadSettings(s, seq)) {
        engine_.setParams(ParamsFromShared(s));
        lastSettingsSeq_ = seq;
    }
}

void SoundComfortApo::PublishMeters(UINT32 frames) {
    framesSinceMeters_ += frames;
    if (!shared_.IsOpen() || framesSinceMeters_ < static_cast<UINT32>(sampleRate_ / 30.0f)) return;
    framesSinceMeters_ = 0;
    const Meters& m = engine_.meters();
    SharedMeters s{};
    s.inputMomentaryLufs = m.inputMomentaryLufs;
    s.inputShortTermLufs = m.inputShortTermLufs;
    s.outputMomentaryLufs = m.outputMomentaryLufs;
    s.outputShortTermLufs = m.outputShortTermLufs;
    s.levelerGainDb = m.levelerGainDb;
    s.compressorGainDb = m.compressorGainDb;
    s.upwardGainDb = m.upwardGainDb;
    s.limiterGainDb = m.limiterGainDb;
    s.dialogBoostDb = m.dialogBoostDb;
    s.voiceProbability = m.voiceProbability;
    s.inputPeakDb = m.inputPeakDb;
    s.outputPeakDb = m.outputPeakDb;
    s.bypassMix = m.bypassMix;
    s.sampleRate = static_cast<uint32_t>(sampleRate_);
    s.channels = channels_;
    s.latencyFrames = static_cast<uint32_t>(engine_.latencyFrames());
    s.processedBlocks = blocks_;
    s.lastUpdateMs = GetTickCount64();
    shared_.WriteMeters(s);
}

STDMETHODIMP_(void) SoundComfortApo::APOProcess(UINT32 numIn, APO_CONNECTION_PROPERTY** in, UINT32 numOut,
                                                APO_CONNECTION_PROPERTY** out) {
    if (!locked_ || numIn != 1 || numOut != 1) return;
    APO_CONNECTION_PROPERTY* src = in[0];
    APO_CONNECTION_PROPERTY* dst = out[0];
    const UINT32 frames = src->u32ValidFrameCount;
    auto* input = reinterpret_cast<float*>(src->pBuffer);
    auto* output = reinterpret_cast<float*>(dst->pBuffer);
    const size_t samples = static_cast<size_t>(frames) * channels_;

    if (src->u32BufferFlags == BUFFER_SILENT) {
        // Silent buffers may hold stale data: process real zeros so the delay line drains cleanly.
        std::memset(output, 0, samples * sizeof(float));
    } else if (output != input) {
        std::memcpy(output, input, samples * sizeof(float));
    }

    ApplySettingsIfChanged();
    engine_.process(output, static_cast<int>(frames));
    ++blocks_;
    if (!loggedFirstBlock_) {
        loggedFirstBlock_ = true;
        ApoLog("first block frames=%u flags=%u inplace=%d", frames, src->u32BufferFlags, input == output ? 1 : 0);
    }
    PublishMeters(frames);

    dst->u32ValidFrameCount = frames;
    dst->u32BufferFlags = BUFFER_VALID;
}

STDMETHODIMP_(UINT32) SoundComfortApo::CalcInputFrames(UINT32 outputFrames) {
    return outputFrames;
}

STDMETHODIMP_(UINT32) SoundComfortApo::CalcOutputFrames(UINT32 inputFrames) {
    return inputFrames;
}

}  // namespace sc
