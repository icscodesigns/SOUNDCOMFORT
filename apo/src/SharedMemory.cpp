// SoundComfort - shared memory access from the effect side.
// Copyright (c) icscodesings. All rights reserved.
#include "SharedMemory.h"

#include <sddl.h>
#include <shlobj.h>

#include <cstring>

namespace sc {

namespace {
// SYSTEM, LocalService and Administrators: full access. Interactive users: read/write.
constexpr wchar_t kSddl[] = L"D:(A;;GA;;;SY)(A;;GA;;;LS)(A;;GA;;;BA)(A;;GRGW;;;IU)(A;;GRGW;;;AU)";
}

SharedSettings SharedMemory::DefaultSettings() {
    SharedSettings s{};
    s.enabled = 1;
    s.targetLufs = -20.0f;
    s.intensity = 0.7f;
    s.compression = 0.5f;
    s.dialog = 0.5f;
    s.peakProtection = 1;
    s.ceilingDb = -1.0f;
    s.outputGainDb = 0.0f;
    s.profile = 0;
    return s;
}

bool SharedMemory::LoadSettingsFile(SharedSettings& out) {
    PWSTR programData = nullptr;
    if (FAILED(SHGetKnownFolderPath(FOLDERID_ProgramData, 0, nullptr, &programData))) return false;
    wchar_t path[MAX_PATH];
    const bool ok = wsprintfW(path, L"%s\\%s", programData, kSettingsFile) > 0;
    CoTaskMemFree(programData);
    if (!ok) return false;
    HANDLE f = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr,
                           OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (f == INVALID_HANDLE_VALUE) return false;
    SharedSettings s{};
    DWORD read = 0;
    const BOOL r = ReadFile(f, &s, sizeof(s), &read, nullptr);
    CloseHandle(f);
    if (!r || read != sizeof(s)) return false;
    out = s;
    return true;
}

bool SharedMemory::Open() {
    if (block_) return true;
    SECURITY_ATTRIBUTES sa{sizeof(sa), nullptr, FALSE};
    PSECURITY_DESCRIPTOR sd = nullptr;
    if (ConvertStringSecurityDescriptorToSecurityDescriptorW(kSddl, SDDL_REVISION_1, &sd, nullptr))
        sa.lpSecurityDescriptor = sd;
    mapping_ = CreateFileMappingW(INVALID_HANDLE_VALUE, sd ? &sa : nullptr, PAGE_READWRITE, 0, sizeof(SharedBlock),
                                  kSharedName);
    bool created = mapping_ && GetLastError() != ERROR_ALREADY_EXISTS;
    if (!mapping_) {
        // No privilege to create a global object: open one created by another instance,
        // or fall back to this session (only happens outside the audio service).
        mapping_ = OpenFileMappingW(FILE_MAP_READ | FILE_MAP_WRITE, FALSE, kSharedName);
        if (!mapping_) {
            mapping_ = CreateFileMappingW(INVALID_HANDLE_VALUE, sd ? &sa : nullptr, PAGE_READWRITE, 0,
                                          sizeof(SharedBlock), kSharedNameLocal);
            created = mapping_ && GetLastError() != ERROR_ALREADY_EXISTS;
        }
    }
    if (sd) LocalFree(sd);
    if (!mapping_) return false;
    block_ = static_cast<SharedBlock*>(MapViewOfFile(mapping_, FILE_MAP_READ | FILE_MAP_WRITE, 0, 0, sizeof(SharedBlock)));
    if (!block_) {
        CloseHandle(mapping_);
        mapping_ = nullptr;
        return false;
    }
    if (created || block_->magic != kSharedMagic) {
        SharedSettings s = DefaultSettings();
        LoadSettingsFile(s);
        block_->version = kSharedVersion;
        block_->settingsSeq = 1;
        MemoryBarrier();
        block_->settings = s;
        MemoryBarrier();
        block_->settingsSeq = 2;
        block_->magic = kSharedMagic;
    }
    InterlockedIncrement(reinterpret_cast<volatile LONG*>(&block_->activeInstances));
    counted_ = true;
    return true;
}

void SharedMemory::Close() {
    if (block_) {
        if (counted_) InterlockedDecrement(reinterpret_cast<volatile LONG*>(&block_->activeInstances));
        UnmapViewOfFile(block_);
        block_ = nullptr;
    }
    counted_ = false;
    if (mapping_) {
        CloseHandle(mapping_);
        mapping_ = nullptr;
    }
}

int32_t SharedMemory::SettingsSeq() const { return block_ ? block_->settingsSeq : -1; }

bool SharedMemory::ReadSettings(SharedSettings& out, int32_t& seq) const {
    if (!block_ || block_->magic != kSharedMagic) return false;
    for (int attempt = 0; attempt < 3; ++attempt) {
        const int32_t s1 = block_->settingsSeq;
        if (s1 & 1) continue;
        MemoryBarrier();
        SharedSettings copy;
        std::memcpy(&copy, const_cast<const SharedSettings*>(&block_->settings), sizeof(copy));
        MemoryBarrier();
        if (block_->settingsSeq == s1) {
            out = copy;
            seq = s1;
            return true;
        }
    }
    return false;
}

void SharedMemory::WriteMeters(const SharedMeters& m) {
    if (!block_) return;
    InterlockedIncrement(reinterpret_cast<volatile LONG*>(&block_->metersSeq));
    std::memcpy(&block_->meters, &m, sizeof(m));
    InterlockedIncrement(reinterpret_cast<volatile LONG*>(&block_->metersSeq));
}

}  // namespace sc
