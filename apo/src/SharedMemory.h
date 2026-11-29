// SoundComfort - shared memory access from the effect side (never blocks).
// Copyright (c) icscodesings. All rights reserved.
#pragma once

#include <windows.h>

#include "../../shared/SharedBlock.h"

namespace sc {

class SharedMemory {
public:
    SharedMemory() = default;
    ~SharedMemory() { Close(); }
    SharedMemory(const SharedMemory&) = delete;
    SharedMemory& operator=(const SharedMemory&) = delete;

    // Creates or opens the mapping. Called outside the real-time path.
    bool Open();
    void Close();
    bool IsOpen() const { return block_ != nullptr; }

    // Real-time safe: returns false if no consistent snapshot could be taken right now.
    bool ReadSettings(SharedSettings& out, int32_t& seq) const;
    int32_t SettingsSeq() const;
    void WriteMeters(const SharedMeters& m);

    // Loads the last settings saved by the app (%ProgramData%\SoundComfort\settings.bin).
    static bool LoadSettingsFile(SharedSettings& out);
    static SharedSettings DefaultSettings();

private:
    HANDLE mapping_ = nullptr;
    SharedBlock* block_ = nullptr;
    bool counted_ = false;
};

}  // namespace sc
