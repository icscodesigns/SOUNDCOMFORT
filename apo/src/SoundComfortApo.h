// SoundComfort - system effect APO that runs the engine inside audiodg.exe.
// Copyright (c) icscodesings. All rights reserved.
#pragma once

#include "ApoInterfaces.h"
#include "SharedMemory.h"
#include "soundcomfort/Engine.h"

namespace sc {

// {DC8FCE02-A4B9-4337-9A83-ADCA07D10AB7}
constexpr CLSID kSoundComfortApoClsid = {0xdc8fce02, 0xa4b9, 0x4337, {0x9a, 0x83, 0xad, 0xca, 0x07, 0xd1, 0x0a, 0xb7}};
constexpr wchar_t kSoundComfortApoClsidString[] = L"{DC8FCE02-A4B9-4337-9A83-ADCA07D10AB7}";
constexpr wchar_t kApoFriendlyName[] = L"SoundComfort";
constexpr wchar_t kApoCopyright[] = L"Copyright (c) icscodesings";

class SoundComfortApo final : public IAudioProcessingObject,
                              public IAudioProcessingObjectRT,
                              public IAudioProcessingObjectConfiguration,
                              public IAudioSystemEffects {
public:
    // outer: controlling unknown when the audio engine aggregates the APO (it usually does).
    explicit SoundComfortApo(IUnknown* outer = nullptr);
    ~SoundComfortApo();

    // Non-delegating IUnknown handed to the aggregating outer object.
    IUnknown* Inner() { return &inner_; }

    // IUnknown (delegates to the controlling unknown)
    STDMETHODIMP QueryInterface(REFIID riid, void** ppv) override;
    STDMETHODIMP_(ULONG) AddRef() override;
    STDMETHODIMP_(ULONG) Release() override;

    // IAudioProcessingObject
    STDMETHODIMP Reset() override;
    STDMETHODIMP GetLatency(HNSTIME* pTime) override;
    STDMETHODIMP GetRegistrationProperties(APO_REG_PROPERTIES** ppRegProps) override;
    STDMETHODIMP Initialize(UINT32 cbDataSize, BYTE* pbyData) override;
    STDMETHODIMP IsInputFormatSupported(IAudioMediaType* pOppositeFormat, IAudioMediaType* pRequested,
                                        IAudioMediaType** ppSupported) override;
    STDMETHODIMP IsOutputFormatSupported(IAudioMediaType* pOppositeFormat, IAudioMediaType* pRequested,
                                         IAudioMediaType** ppSupported) override;
    STDMETHODIMP GetInputChannelCount(UINT32* pu32ChannelCount) override;

    // IAudioProcessingObjectRT
    STDMETHODIMP_(void) APOProcess(UINT32 numIn, APO_CONNECTION_PROPERTY** in, UINT32 numOut,
                                   APO_CONNECTION_PROPERTY** out) override;
    STDMETHODIMP_(UINT32) CalcInputFrames(UINT32 outputFrames) override;
    STDMETHODIMP_(UINT32) CalcOutputFrames(UINT32 inputFrames) override;

    // IAudioProcessingObjectConfiguration
    STDMETHODIMP LockForProcess(UINT32 numIn, APO_CONNECTION_DESCRIPTOR** in, UINT32 numOut,
                                APO_CONNECTION_DESCRIPTOR** out) override;
    STDMETHODIMP UnlockForProcess() override;

    static HRESULT CheckFormat(IAudioMediaType* format);
    static Params ParamsFromShared(const SharedSettings& s);

private:
    HRESULT CheckInputFormat(IAudioMediaType* pOpposite, IAudioMediaType* pRequested, IAudioMediaType** ppSupported);
    bool loggedFirstBlock_ = false;

    void ApplySettingsIfChanged();
    void PublishMeters(UINT32 frames);

    HRESULT NonDelegatingQueryInterface(REFIID riid, void** ppv);
    ULONG NonDelegatingAddRef();
    ULONG NonDelegatingRelease();

    struct InnerUnknown final : IUnknown {
        SoundComfortApo* self;
        STDMETHODIMP QueryInterface(REFIID riid, void** ppv) override { return self->NonDelegatingQueryInterface(riid, ppv); }
        STDMETHODIMP_(ULONG) AddRef() override { return self->NonDelegatingAddRef(); }
        STDMETHODIMP_(ULONG) Release() override { return self->NonDelegatingRelease(); }
    };
    InnerUnknown inner_;
    IUnknown* outer_;

    volatile LONG refs_ = 1;
    bool locked_ = false;
    UINT32 channels_ = 2;
    float sampleRate_ = 48000;
    Engine engine_;
    SharedMemory shared_;
    int32_t lastSettingsSeq_ = -1;
    uint64_t blocks_ = 0;
    uint32_t framesSinceMeters_ = 0;
};

}  // namespace sc
