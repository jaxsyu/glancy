#pragma once

#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#ifndef _WIN32_WINNT
#define _WIN32_WINNT 0x0a00
#endif
#include <windows.h>
#include <stdint.h>

// Handed down to one child under the preview host's token. The WPF
// process gets a read-only handle with stream bytes or the shell selection.
constexpr DWORD MaxBytes = 2 * 1024 * 1024 + 1;
constexpr UINT ThemeMessage = WM_APP + 421, FocusMessage = WM_APP + 422;
constexpr wchar_t FrameProperty[] = L"Glancy.Preview.D2C35586";

struct Header {
    uint32_t signature, length;
    uint64_t frame;
    uint32_t owner, background, foreground, reserved;
};
static_assert(sizeof(Header) == 32);

struct Reader {
    HANDLE job = nullptr, process = nullptr;
    DWORD id = 0;
    bool Start(HINSTANCE module, HANDLE section) noexcept;
    void Stop() noexcept;
    HWND Child(HWND parent) const noexcept;
};
