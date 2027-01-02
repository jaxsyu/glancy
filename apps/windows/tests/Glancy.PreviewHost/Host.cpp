// Desktop-only regression harness. Does not register or activate a shell
// extension. Exercises the exact DLL next to a specified candidate.
#include "../../src/Glancy.Preview/Native/Bridge.h"
#include <objbase.h>
#include <shobjidl.h>
#include <shlwapi.h>
#include <stdio.h>
#include <wchar.h>

static constexpr CLSID PreviewClass = { 0xd2c35586, 0x06c9, 0x4119, {0xb3,0x75,0xd9,0x0f,0x59,0x13,0x87,0x18} };
static constexpr CLSID FilePreviewClass = { 0x76e8655f, 0xb544, 0x4ac7, {0xa2,0xdc,0x31,0x87,0x9c,0x77,0xf8,0xc1} };
static IPreviewHandler* preview;
static IInitializeWithStream* input;
static IPreviewHandlerVisuals* visuals;
static HWND window;
static bool reenter = false, interrupted = false;
static wchar_t sample[MAX_PATH];
static DWORD hold = 800;

#define CHECK(test) do { if (!(test)) { printf("FAIL line=%d %s (last error=%lu)\n", \
    __LINE__, #test, GetLastError()); return false; } } while (false)
#define OK(call) do { HRESULT hr = (call); if (FAILED(hr)) { \
    printf("FAIL line=%d %s (hr=0x%08lx)\n", __LINE__, #call, (unsigned long)hr); return false; } } while (false)

static LRESULT CALLBACK Events(HWND hwnd, UINT msg, WPARAM w, LPARAM l) {
    if (msg == WM_PARENTNOTIFY && LOWORD(w) == WM_CREATE && reenter) {
        reenter = false;
        preview->Unload();
    }
    if (msg == WM_CLOSE || (msg == WM_KEYDOWN && w == VK_ESCAPE)) { interrupted = true; return 0; }
    return DefWindowProcW(hwnd, msg, w, l);
}

template<class Ready>
static bool Pump(DWORD ms, Ready ready) {
    ULONGLONG until = GetTickCount64() + ms;
    do {
        MSG msg;
        while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE)) {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
            if (interrupted) return false;
        }
        if (ready()) return true;
        MsgWaitForMultipleObjects(0, nullptr, FALSE, 12, QS_ALLINPUT);
    } while (GetTickCount64() < until);
    return false;
}

static bool Pause(DWORD ms) {
    Pump(ms, [] { return false; });
    return !interrupted;
}

static bool WriteSample() {
    wchar_t temp[MAX_PATH];
    DWORD len = GetTempPathW(MAX_PATH, temp);
    CHECK(len && len < MAX_PATH - 15 && GetTempFileNameW(temp, L"glp", 0, sample));
    HANDLE file = CreateFileW(sample, GENERIC_WRITE, 0, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    CHECK(file != INVALID_HANDLE_VALUE);
    const char first[] = "# 北岸图书馆 · Preview\n\n没有打开主窗口。质能关系 $E=mc^2$。\n\n"
        "> 只读引用 · $x$ · Read only\n\n- 座位 19 / 24\n- North window\n\n"
        "| 区域 | 空位 |\n|---|---:|\n| 北窗长桌 | 5 |\n\n"
        "\x60\x60\x60text\n  alpha\t阅读 beta gamma delta epsilon zeta eta theta iota kappa lambda mu nu xi\n\x60\x60\x60\n\n"
        "![封面替代文字](cover.png) · [参考资料](https://example.invalid/)\n\n";
    const char line[] = "巡查记录 · A quiet reading room.\n\n";
    const char last[] = "## 末节 · PREVIEW-END\n";
    auto write = [&](const char* bytes, DWORD size) {
        DWORD count;
        return WriteFile(file, bytes, size, &count, nullptr) && count == size;
    };
    bool success = write(first, sizeof(first) - 1);
    for (int i = 0; i < 65 && success; ++i) success = write(line, sizeof(line) - 1);
    success = success && write(last, sizeof(last) - 1);
    CloseHandle(file);
    return success;
}

static bool Begin() {
    IStream* stream = nullptr;
    OK(SHCreateStreamOnFileEx(sample, STGM_READ | STGM_SHARE_DENY_WRITE, 0, FALSE, nullptr, &stream));
    HRESULT initialized = input->Initialize(stream, STGM_READ);
    stream->Release();
    OK(initialized);
    RECT bounds;
    CHECK(GetClientRect(window, &bounds));
    OK(preview->SetWindow(window, &bounds));
    return true;
}

static bool Exclusive() {
    HANDLE test = CreateFileW(sample, GENERIC_READ | GENERIC_WRITE, 0, nullptr, OPEN_EXISTING, 0, nullptr);
    if (test == INVALID_HANDLE_VALUE) return false;
    CloseHandle(test);
    return true;
}

static HWND Frame() { return GetWindow(window, GW_CHILD); }
static HWND Child() { HWND frame = Frame(); return frame ? GetWindow(frame, GW_CHILD) : nullptr; }

// Test actual output, not just successful setter calls. The document
// leaves a gutter at the upper left at both host widths.
static bool Paper(HWND child, COLORREF expected) {
    HIGHCONTRASTW contrast{};
    contrast.cbSize = sizeof(contrast);
    CHECK(SystemParametersInfoW(SPI_GETHIGHCONTRAST, sizeof(contrast), &contrast, 0));
    if (contrast.dwFlags & HCF_HIGHCONTRASTON) expected = GetSysColor(COLOR_WINDOW);
    POINT at{8, 8};
    CHECK(Child() == child && ClientToScreen(child, &at) && WindowFromPoint(at) == child);
    HDC screen = GetDC(nullptr);
    CHECK(screen);
    COLORREF color = GetPixel(screen, at.x, at.y);
    ReleaseDC(nullptr, screen);
    printf("Paper RGB %d %d %d expected %d %d %d\n", GetRValue(color), GetGValue(color),
        GetBValue(color), GetRValue(expected), GetGValue(expected), GetBValue(expected));
    return color == expected;
}

static bool Sequence() {
    CHECK(WriteSample());
    CHECK(Begin() && !Exclusive());
    reenter = true;
    HRESULT aborted = preview->DoPreview();
    CHECK(aborted == E_ABORT && !reenter && !Frame() && Exclusive());
    puts("PASS synchronous WM_PARENTNOTIFY -> Unload");
    for (int i = 0; i < 3; ++i) {
        CHECK(Begin());
        OK(preview->DoPreview());
        OK(preview->Unload());
        CHECK(!Frame() && Exclusive());
    }
    puts("PASS 3 early unloads before queued reads");
    CHECK(Begin());
    OK(visuals->SetBackgroundColor(RGB(255,255,255)));
    OK(visuals->SetTextColor(RGB(32,35,42)));
    OK(preview->DoPreview());
    // Resolve the read notification now. Change appearance *after*
    // releasing the stream, during the cold start of the WPF child.
    MSG read;
    CHECK(PeekMessageW(&read, Frame(), WM_APP + 420, WM_APP + 420, PM_REMOVE));
    DispatchMessageW(&read);
    CHECK(Exclusive());
    printf("stream closed before child=%d\n", Child() == nullptr);
    OK(visuals->SetBackgroundColor(RGB(32,34,37)));
    OK(visuals->SetTextColor(RGB(235,237,239)));
    CHECK(Pump(15000, [] { return Child() != nullptr; }));
    DWORD pid = 0;
    HWND child = Child();
    CHECK(GetWindowThreadProcessId(child, &pid) && pid != GetCurrentProcessId());
    HANDLE process = OpenProcess(SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    CHECK(process);
    wchar_t name[32768];
    DWORD size = ARRAYSIZE(name);
    CHECK(QueryFullProcessImageNameW(process, 0, name, &size));
    CHECK(_wcsicmp(PathFindFileNameW(name), L"Glancy.Preview.exe") == 0);
    CHECK(Pause(1300) && Child() == child);
    printf("CHECK DARK child pid=%lu\n", pid);
    CHECK(Pause(hold));
    CHECK(Paper(child, RGB(32,34,37)));
    RECT narrow{0, 0, 360, 544};
    OK(preview->SetRect(&narrow));
    OK(visuals->SetBackgroundColor(RGB(255,255,255)));
    OK(visuals->SetTextColor(RGB(32,35,42)));
    CHECK(Pump(3000, [child] {
        RECT rect;
        return GetClientRect(child, &rect) && rect.right == 360 && rect.bottom == 544;
    }));
    puts("CHECK LIGHT 360x544");
    CHECK(Pause(hold));
    CHECK(Paper(child, RGB(255,255,255)));
    OK(preview->SetFocus());
    MSG message{};
    message.hwnd = window;
    message.message = WM_KEYDOWN;
    message.wParam = VK_END;
    CHECK(preview->TranslateAccelerator(&message) == S_OK);
    puts("CHECK END");
    CHECK(Pause(hold) && Child() == child);
    OK(preview->Unload());
    CHECK(Pump(4000, [process] { return WaitForSingleObject(process, 0) == WAIT_OBJECT_0; }));
    CloseHandle(process);
    CHECK(!Frame() && Exclusive());
    puts("PASS full stream release, resize, navigation dispatch, child exit");
    return true;
}

static bool FileSequence() {
    // Give the same synthetic document an actual Markdown extension.
    // MoveFileW never overwrites a pre-existing file.
    wchar_t markdown[MAX_PATH];
    CHECK(wcslen(sample) + 4 <= ARRAYSIZE(markdown));
    wcscpy(markdown, sample);
    wcscat(markdown, L".md");
    CHECK(MoveFileW(sample, markdown));
    wcscpy(sample, markdown);
    IInitializeWithFile* file = nullptr;
    OK(preview->QueryInterface(IID_IInitializeWithFile, (void**)&file));
    CHECK(file->Initialize(L"relative.md", STGM_READ) == E_INVALIDARG);
    OK(file->Initialize(sample, STGM_READ));
    CHECK(file->Initialize(sample, STGM_READ) == HRESULT_FROM_WIN32(ERROR_ALREADY_INITIALIZED));
    file->Release();
    CHECK(Exclusive());
    RECT bounds;
    CHECK(GetClientRect(window, &bounds));
    OK(preview->SetWindow(window, &bounds));
    OK(preview->DoPreview());
    CHECK(Pump(15000, [] { return Child() != nullptr; }));
    DWORD pid = 0;
    HWND child = Child();
    CHECK(GetWindowThreadProcessId(child, &pid) && pid != GetCurrentProcessId());
    HANDLE process = OpenProcess(SYNCHRONIZE, FALSE, pid);
    CHECK(process);
    CHECK(Pause(hold) && Child() == child && Exclusive());
    OK(preview->Unload());
    CHECK(Pump(4000, [process] { return WaitForSingleObject(process, 0) == WAIT_OBJECT_0; }));
    CloseHandle(process);
    CHECK(!Frame() && Exclusive());
    puts("PASS explicit Markdown file, one initialization, unlock and child exit");
    return true;
}

static bool Run(HMODULE dll) {
    using GetFactory = HRESULT (WINAPI*)(REFCLSID, REFIID, void**);
    auto get = reinterpret_cast<GetFactory>(GetProcAddress(dll, "DllGetClassObject"));
    auto idle = reinterpret_cast<HRESULT (WINAPI*)()>(GetProcAddress(dll, "DllCanUnloadNow"));
    CHECK(get && idle && idle() == S_OK);
    IClassFactory* factory = nullptr;
    OK(get(PreviewClass, IID_IClassFactory, (void**)&factory));
    HRESULT create = factory->CreateInstance(nullptr, IID_IPreviewHandler, (void**)&preview);
    factory->Release();
    OK(create);
    CHECK(idle() == S_FALSE);
    OK(preview->QueryInterface(IID_IInitializeWithStream, (void**)&input));
    OK(preview->QueryInterface(IID_IPreviewHandlerVisuals, (void**)&visuals));
    bool passed = Sequence() && FileSequence();
    preview->Unload();
    visuals->Release();
    input->Release();
    preview->Release();
    CHECK(idle() == S_OK);
    CHECK(passed);

    OK(get(FilePreviewClass, IID_IClassFactory, (void**)&factory));
    create = factory->CreateInstance(nullptr, IID_IPreviewHandler, (void**)&preview);
    factory->Release();
    OK(create);
    CHECK(preview->QueryInterface(IID_IInitializeWithStream, (void**)&input) == E_NOINTERFACE);
    passed = FileSequence();
    preview->Unload();
    preview->Release();
    CHECK(idle() == S_OK);
    return passed;
}

int wmain(int argc, wchar_t** argv) {
    if (argc < 2 || argc > 3 || PathIsRelativeW(argv[1]) ||
        _wcsicmp(PathFindFileNameW(argv[1]), L"Glancy.PreviewHandler.dll") != 0) return 2;
    if (argc == 3) {
        if (wcscmp(argv[2], L"--observe") != 0) return 2;
        hold = 5500;
    }
    setvbuf(stdout, nullptr, _IONBF, 0);
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    if (FAILED(OleInitialize(nullptr))) return 3;
    HMODULE dll = LoadLibraryExW(argv[1], nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!dll) { printf("LoadLibrary failed: %lu\n", GetLastError()); return 4; }
    WNDCLASSW wc{};
    wc.lpfnWndProc = Events;
    wc.hInstance = GetModuleHandleW(nullptr);
    wc.lpszClassName = L"GlancyPreviewTestHost";
    wc.hbrBackground = (HBRUSH)(COLOR_WINDOW+1);
    wc.hCursor = LoadCursorW(nullptr, IDC_ARROW);
    if (!RegisterClassW(&wc)) return 5;
    window = CreateWindowW(wc.lpszClassName, L"Glancy Preview • COM test host",
        WS_OVERLAPPEDWINDOW | WS_VISIBLE | WS_CLIPCHILDREN, 16, 12, 577, 695,
        nullptr, nullptr, wc.hInstance, nullptr);
    bool passed = window && Run(dll);
    if (window) DestroyWindow(window);
    if (sample[0] && !DeleteFileW(sample)) passed = false;
    FreeLibrary(dll);
    OleUninitialize();
    return passed ? 0 : 1;
}
