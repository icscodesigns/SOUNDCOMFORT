// SoundComfort - COM in-process server entry points for the APO.
// Copyright (c) icscodesings. All rights reserved.
#include <windows.h>
#include <olectl.h>

#include <new>
#include <string>

#include "SoundComfortApo.h"
#include "ApoLog.h"

namespace sc {

volatile LONG g_objects = 0;
volatile LONG g_locks = 0;
HMODULE g_module = nullptr;

namespace {

class ClassFactory final : public IClassFactory {
public:
    STDMETHODIMP QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        if (riid == __uuidof(IUnknown) || riid == __uuidof(IClassFactory)) {
            *ppv = static_cast<IClassFactory*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    STDMETHODIMP_(ULONG) AddRef() override { return 2; }   // static instance
    STDMETHODIMP_(ULONG) Release() override { return 1; }

    STDMETHODIMP CreateInstance(IUnknown* outer, REFIID riid, void** ppv) override {
        wchar_t iid[64] = L"";
        StringFromGUID2(riid, iid, 64);
        char a[64] = "";
        WideCharToMultiByte(CP_UTF8, 0, iid, -1, a, 64, nullptr, nullptr);
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        // The audio engine aggregates APOs: then only IUnknown may be requested (COM rule).
        if (outer && riid != __uuidof(IUnknown)) {
            ApoLog("CreateInstance %s aggregated -> CLASS_E_NOAGGREGATION", a);
            return CLASS_E_NOAGGREGATION;
        }
        auto* apo = new (std::nothrow) SoundComfortApo(outer);
        if (!apo) return E_OUTOFMEMORY;
        // Created with one reference on the inner unknown; hand it over or drop it.
        const HRESULT hr = apo->Inner()->QueryInterface(riid, ppv);
        apo->Inner()->Release();
        ApoLog("CreateInstance %s aggregated=%d -> 0x%08lx", a, outer ? 1 : 0, static_cast<unsigned long>(hr));
        return hr;
    }
    STDMETHODIMP LockServer(BOOL lock) override {
        if (lock) InterlockedIncrement(&g_locks);
        else InterlockedDecrement(&g_locks);
        return S_OK;
    }
};

ClassFactory g_factory;

LSTATUS setString(HKEY key, const wchar_t* name, const std::wstring& value) {
    return RegSetValueExW(key, name, 0, REG_SZ, reinterpret_cast<const BYTE*>(value.c_str()),
                          static_cast<DWORD>((value.size() + 1) * sizeof(wchar_t)));
}
LSTATUS setDword(HKEY key, const wchar_t* name, DWORD value) {
    return RegSetValueExW(key, name, 0, REG_DWORD, reinterpret_cast<const BYTE*>(&value), sizeof(value));
}

std::wstring guidString(const GUID& g) {
    wchar_t buf[64];
    StringFromGUID2(g, buf, 64);
    return buf;
}

}  // namespace
}  // namespace sc

using namespace sc;

extern "C" BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        g_module = instance;
        DisableThreadLibraryCalls(instance);
        wchar_t exe[MAX_PATH] = L"";
        GetModuleFileNameW(nullptr, exe, MAX_PATH);
        char exeA[MAX_PATH] = "";
        WideCharToMultiByte(CP_UTF8, 0, exe, -1, exeA, MAX_PATH, nullptr, nullptr);
        ApoLog("DLL loaded in %s", exeA);
    }
    return TRUE;
}

STDAPI DllGetClassObject(REFCLSID clsid, REFIID riid, void** ppv) {
    if (!ppv) return E_POINTER;
    *ppv = nullptr;
    if (clsid != kSoundComfortApoClsid) return CLASS_E_CLASSNOTAVAILABLE;
    const HRESULT hr = g_factory.QueryInterface(riid, ppv);
    ApoLog("DllGetClassObject -> 0x%08lx", static_cast<unsigned long>(hr));
    return hr;
}

STDAPI DllCanUnloadNow() { return (g_objects == 0 && g_locks == 0) ? S_OK : S_FALSE; }

STDAPI DllRegisterServer() {
    wchar_t path[MAX_PATH];
    if (!GetModuleFileNameW(g_module, path, MAX_PATH)) return HRESULT_FROM_WIN32(GetLastError());
    const std::wstring clsid = kSoundComfortApoClsidString;

    // COM class.
    HKEY key = nullptr;
    std::wstring sub = L"SOFTWARE\\Classes\\CLSID\\" + clsid;
    if (RegCreateKeyExW(HKEY_LOCAL_MACHINE, sub.c_str(), 0, nullptr, 0, KEY_WRITE, nullptr, &key, nullptr))
        return SELFREG_E_CLASS;
    setString(key, nullptr, kApoFriendlyName);
    RegCloseKey(key);
    sub += L"\\InprocServer32";
    if (RegCreateKeyExW(HKEY_LOCAL_MACHINE, sub.c_str(), 0, nullptr, 0, KEY_WRITE, nullptr, &key, nullptr))
        return SELFREG_E_CLASS;
    setString(key, nullptr, path);
    setString(key, L"ThreadingModel", L"Both");
    RegCloseKey(key);

    // Audio engine APO registration (same values GetRegistrationProperties returns).
    sub = L"SOFTWARE\\Classes\\AudioEngine\\AudioProcessingObjects\\" + clsid;
    if (RegCreateKeyExW(HKEY_LOCAL_MACHINE, sub.c_str(), 0, nullptr, 0, KEY_WRITE, nullptr, &key, nullptr))
        return SELFREG_E_CLASS;
    setString(key, L"FriendlyName", kApoFriendlyName);
    setString(key, L"Copyright", kApoCopyright);
    setDword(key, L"MajorVersion", 1);
    setDword(key, L"MinorVersion", 0);
    setDword(key, L"Flags", APO_FLAG_INPLACE | APO_FLAG_DEFAULT);
    setDword(key, L"MinInputConnections", 1);
    setDword(key, L"MaxInputConnections", 1);
    setDword(key, L"MinOutputConnections", 1);
    setDword(key, L"MaxOutputConnections", 1);
    setDword(key, L"MaxInstances", 0xffffffff);
    setDword(key, L"NumAPOInterfaces", 1);
    setString(key, L"APOInterface0", guidString(__uuidof(IAudioProcessingObject)));
    RegCloseKey(key);
    return S_OK;
}

STDAPI DllUnregisterServer() {
    const std::wstring clsid = kSoundComfortApoClsidString;
    RegDeleteTreeW(HKEY_LOCAL_MACHINE, (L"SOFTWARE\\Classes\\CLSID\\" + clsid).c_str());
    RegDeleteTreeW(HKEY_LOCAL_MACHINE, (L"SOFTWARE\\Classes\\AudioEngine\\AudioProcessingObjects\\" + clsid).c_str());
    return S_OK;
}
