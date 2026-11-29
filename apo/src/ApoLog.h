// SoundComfort - diagnostic log of the effect (C:\ProgramData\SoundComfort\apo.log).
// Only configuration calls are logged, never the real-time path (except the first block).
// Copyright (c) icscodesings. All rights reserved.
#pragma once
#include <windows.h>
#include <shlobj.h>
#include <cstdarg>
#include <cstdio>

namespace sc {

inline void ApoLog(const char* fmt, ...) {
    wchar_t* base = nullptr;
    if (FAILED(SHGetKnownFolderPath(FOLDERID_ProgramData, 0, nullptr, &base))) return;
    wchar_t path[MAX_PATH];
    const bool ok = wsprintfW(path, L"%s\\SoundComfort\\apo.log", base) > 0;
    CoTaskMemFree(base);
    if (!ok) return;
    HANDLE f = CreateFileW(path, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_ALWAYS,
                           FILE_ATTRIBUTE_NORMAL, nullptr);
    if (f == INVALID_HANDLE_VALUE) return;
    LARGE_INTEGER size{};
    if (GetFileSizeEx(f, &size) && size.QuadPart > 1024 * 1024) {  // keep it small
        CloseHandle(f);
        return;
    }
    char line[1024];
    SYSTEMTIME t;
    GetLocalTime(&t);
    int n = std::snprintf(line, sizeof(line), "%04u-%02u-%02u %02u:%02u:%02u.%03u pid=%lu ", t.wYear, t.wMonth, t.wDay,
                          t.wHour, t.wMinute, t.wSecond, t.wMilliseconds, GetCurrentProcessId());
    va_list args;
    va_start(args, fmt);
    n += std::vsnprintf(line + n, sizeof(line) - n - 2, fmt, args);
    va_end(args);
    if (n > static_cast<int>(sizeof(line)) - 3) n = sizeof(line) - 3;
    line[n++] = '\r';
    line[n++] = '\n';
    DWORD written = 0;
    WriteFile(f, line, static_cast<DWORD>(n), &written, nullptr);
    CloseHandle(f);
}

}  // namespace sc
