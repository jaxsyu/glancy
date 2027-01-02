#include "Bridge.h"
#include <objbase.h>
#include <ocidl.h>
#include <commctrl.h>
#include <propsys.h>
#include <shobjidl.h>

// Native apartment server for the system's low-integrity Prevhost.
// Do not load the CLR, parsers or application resources in the surrogate.
static HINSTANCE module;
static LONG locks;
constexpr CLSID PreviewClass = { 0xd2c35586, 0x06c9, 0x4119, { 0xb3, 0x75, 0xd9, 0x0f, 0x59, 0x13, 0x87, 0x18 } };
// Keep the stream handler for existing clients. Explorer prefers streams
// when both are offered, so the file handler exposes only file initialization.
constexpr CLSID FilePreviewClass = { 0x76e8655f, 0xb544, 0x4ac7, { 0xa2, 0xdc, 0x31, 0x87, 0x9c, 0x77, 0xf8, 0xc1 } };
constexpr UINT ReadMessage = WM_APP + 420;
constexpr UINT_PTR WatchChild = 1;

struct Preview final : IPreviewHandler, IInitializeWithStream, IInitializeWithFile, IObjectWithSite, IOleWindow, IPreviewHandlerVisuals {
    LONG refs = 1;
    IUnknown* site = nullptr;
    IStream* stream = nullptr;
    wchar_t* selection = nullptr;
    HWND parent = nullptr, frame = nullptr;
    RECT rect{};
    HANDLE section = nullptr;
    Header* data = nullptr;
    COLORREF background = CLR_INVALID, foreground = CLR_INVALID;
    Reader reader;
    bool reading = false, focusPending = false;
    ULONGLONG started = 0;
    ULONG generation = 0;

    static void* operator new(size_t size) noexcept { return CoTaskMemAlloc(size); }
    static void operator delete(void* p) noexcept { CoTaskMemFree(p); }
    const bool fileOnly;
    explicit Preview(bool file) : fileOnly(file) { InterlockedIncrement(&locks); }
    ~Preview() {
        Unload();
        if (site) site->Release();
        InterlockedDecrement(&locks);
    }

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** out) override {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (id == IID_IUnknown || id == IID_IPreviewHandler) *out = static_cast<IPreviewHandler*>(this);
        else if (!fileOnly && id == IID_IInitializeWithStream) *out = static_cast<IInitializeWithStream*>(this);
        else if (id == IID_IInitializeWithFile) *out = static_cast<IInitializeWithFile*>(this);
        else if (id == IID_IObjectWithSite) *out = static_cast<IObjectWithSite*>(this);
        else if (id == IID_IOleWindow) *out = static_cast<IOleWindow*>(this);
        else if (id == IID_IPreviewHandlerVisuals) *out = static_cast<IPreviewHandlerVisuals*>(this);
        else return E_NOINTERFACE;
        AddRef();
        return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&refs); }
    ULONG STDMETHODCALLTYPE Release() override {
        ULONG remaining = InterlockedDecrement(&refs);
        if (!remaining) delete this;
        return remaining;
    }

    HRESULT STDMETHODCALLTYPE SetSite(IUnknown* value) override {
        if (value) value->AddRef();
        auto old = site;
        site = value;
        if (old) old->Release();
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetSite(REFIID id, void** out) override {
        if (!out) return E_POINTER;
        *out = nullptr;
        return site ? site->QueryInterface(id, out) : E_FAIL;
    }
    HRESULT STDMETHODCALLTYPE GetWindow(HWND* result) override {
        if (!result) return E_POINTER;
        *result = frame ? frame : parent;
        return *result ? S_OK : E_FAIL;
    }
    HRESULT STDMETHODCALLTYPE ContextSensitiveHelp(BOOL) override { return E_NOTIMPL; }

    HRESULT STDMETHODCALLTYPE Initialize(IStream* input, DWORD) override {
        if (!input) return E_POINTER;
        if (stream || selection || frame) return HRESULT_FROM_WIN32(ERROR_ALREADY_INITIALIZED);
        input->AddRef();
        stream = input;
        return S_OK;
    }

    // Only an explicit file initialization can supply a base directory.
    // Never derive it from IStream::Stat, display names or Markdown.
    HRESULT STDMETHODCALLTYPE Initialize(LPCWSTR path, DWORD) override {
        if (stream || selection || frame) return HRESULT_FROM_WIN32(ERROR_ALREADY_INITIALIZED);
        if (!path) return E_POINTER;
        size_t length = wcsnlen(path, 32768);
        if (length < 4 || length >= 32767 || path[1] != ':' || path[2] != L'\\') return E_INVALIDARG;
        selection = (wchar_t*)CoTaskMemAlloc((length + 1) * sizeof(wchar_t));
        if (!selection) return E_OUTOFMEMORY;
        CopyMemory(selection, path, (length + 1) * sizeof(wchar_t));
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE SetWindow(HWND window, const RECT* area) override {
        if (!area || !IsWindow(window)) return E_INVALIDARG;
        if (frame && window != parent) {
            SetLastError(0);
            if (!SetParent(frame, window) && GetLastError()) return E_FAIL;
        }
        parent = window;
        return SetRect(area);
    }
    HRESULT STDMETHODCALLTYPE SetRect(const RECT* area) override {
        if (!area || area->right < area->left || area->bottom < area->top ||
            (int64_t)area->right - area->left > 100000 || (int64_t)area->bottom - area->top > 100000)
            return E_INVALIDARG;
        rect = *area;
        if (frame) MoveWindow(frame, rect.left, rect.top, rect.right - rect.left, rect.bottom - rect.top, TRUE);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE SetFocus() override {
        if (!frame) return E_FAIL;
        if (HWND child = reader.Child(frame)) PostMessageW(child, FocusMessage, 0, 0);
        else {
            focusPending = true;
            ::SetFocus(frame);
        }
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE QueryFocus(HWND* result) override {
        if (!result) return E_POINTER;
        *result = GetFocus();
        return *result ? S_OK : S_FALSE;
    }
    HRESULT STDMETHODCALLTYPE TranslateAccelerator(MSG* message) override {
        if (!message) return E_POINTER;
        auto key = message->wParam;
        if (frame && message->message == WM_KEYDOWN && key >= VK_PRIOR && key <= VK_DOWN) {
            if (HWND child = reader.Child(frame))
                return PostMessageW(child, WM_KEYDOWN, key, message->lParam) ? S_OK : S_FALSE;
        }
        IPreviewHandlerFrame* target = nullptr;
        if (FAILED(GetSite(IID_IPreviewHandlerFrame, (void**)&target))) return S_FALSE;
        HRESULT result = target->TranslateAccelerator(message);
        target->Release();
        return result;
    }

    void Theme() {
        if (data) {
            data->background = background;
            data->foreground = foreground;
        }
        if (frame) if (HWND child = reader.Child(frame))
            PostMessageW(child, ThemeMessage, background, foreground);
    }
    HRESULT STDMETHODCALLTYPE SetBackgroundColor(COLORREF color) override {
        background = color;
        Theme();
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE SetTextColor(COLORREF color) override {
        foreground = color;
        Theme();
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE SetFont(const LOGFONTW*) override { return E_NOTIMPL; }

    void ReleaseInput() {
        if (data) UnmapViewOfFile(data);
        if (section) CloseHandle(section);
        data = nullptr;
        section = nullptr;
        CoTaskMemFree(selection);
        selection = nullptr;
        auto old = stream;
        stream = nullptr;
        if (old) old->Release();
    }
    HRESULT STDMETHODCALLTYPE Unload() override {
        ++generation;
        focusPending = false;
        started = 0;
        reader.Stop();
        HWND old = frame;
        frame = nullptr;
        if (old) {
            RemoveWindowSubclass(old, Messages, 1);
            RemovePropW(old, FrameProperty);
        }
        // Release may pump an activation. No member of a new request
        // may be touched after that point.
        ReleaseInput();
        if (old) DestroyWindow(old);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE DoPreview() override {
        if ((!stream && !selection) || frame || section || !IsWindow(parent)) return E_UNEXPECTED;
        focusPending = false;
        started = 0;
        ULONG request = ++generation;
        constexpr DWORD size = sizeof(Header) + MaxBytes;
        section = CreateFileMappingW(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, size, nullptr);
        data = section ? (Header*)MapViewOfFile(section, FILE_MAP_WRITE, 0, 0, size) : nullptr;
        if (!data) { ReleaseInput(); return E_OUTOFMEMORY; }
        // WM_PARENTNOTIFY is synchronous. A host may unload us or
        // initialize the next file before CreateWindowEx returns.
        HWND created = CreateWindowExW(0, L"STATIC", L"", WS_CHILD | WS_CLIPCHILDREN | SS_CENTER | SS_CENTERIMAGE,
            rect.left, rect.top, rect.right - rect.left, rect.bottom - rect.top, parent, nullptr, module, nullptr);
        if (request != generation || !data || (!stream && !selection)) {
            if (created) DestroyWindow(created);
            return E_ABORT;
        }
        frame = created;
        if (!frame || !SetPropW(frame, FrameProperty, (HANDLE)(uintptr_t)GetCurrentProcessId()) ||
            !SetWindowSubclass(frame, Messages, 1, (DWORD_PTR)this)) {
            Unload();
            return E_FAIL;
        }
        *data = { 0x31504C47, 0, (uint64_t)frame, GetCurrentProcessId(), background, foreground, 0 };
        ShowWindow(frame, SW_SHOWNOACTIVATE);
        if (request != generation || frame != created || !data || (!stream && !selection)) return E_ABORT;
        if (!PostMessageW(frame, ReadMessage, request, 0)) { Unload(); return E_FAIL; }
        return S_OK;
    }

    void Failed() {
        reader.Stop();
        if (frame) {
            KillTimer(frame, WatchChild);
            SetWindowTextW(frame, PRIMARYLANGID(GetUserDefaultUILanguage()) == LANG_CHINESE
                ? L"无法预览该文档。" : L"Preview unavailable.");
        }
    }

    // One bounded read per dispatch. Stream calls can pump a second
    // activation, so never hand COM a pointer into releasable shared memory.
    void ReadNext(ULONG request) {
        if (request != generation || reading || !data || !frame) return;
        if (selection) {
            data->reserved = 1;
            data->length = (DWORD)(wcslen(selection) * sizeof(wchar_t));
            CopyMemory(data + 1, selection, data->length);
            if (!StartReader()) Failed();
            if (request == generation) ReleaseInput();
            return;
        }
        if (!stream) return;
        BYTE chunk[64 * 1024];
        ULONG length = 0, amount = MaxBytes - data->length;
        if (amount > sizeof(chunk)) amount = sizeof(chunk);
        auto current = stream;
        reading = true;
        current->AddRef();
        HRESULT status = current->Read(chunk, amount, &length);
        current->Release();
        reading = false;
        if (request != generation || !data || current != stream || !frame) {
            if ((stream || selection) && data && frame) PostMessageW(frame, ReadMessage, generation, 0);
            return;
        }
        if (SUCCEEDED(status) && length <= amount) {
            CopyMemory((BYTE*)(data + 1) + data->length, chunk, length);
            data->length += length;
            if (status == S_OK && length > 0 && data->length < MaxBytes) {
                if (PostMessageW(frame, ReadMessage, request, 0)) return;
            } else if (StartReader()) {
                ReleaseInput();
                return;
            }
        }
        Failed();
        if (request == generation) ReleaseInput();
    }

    bool StartReader() {
        if (!reader.Start(module, section)) return false;
        started = GetTickCount64();
        return SetTimer(frame, WatchChild, 250, nullptr) != 0;
    }

    void CheckChild() {
        if (!reader.process) return;
        if (WaitForSingleObject(reader.process, 0) != WAIT_TIMEOUT) { Failed(); return; }
        if (!started) return;
        HWND child = reader.Child(frame);
        if (!child) {
            if (GetTickCount64() - started >= 15000) Failed();
            return;
        }
        // Color, size and focus may have changed while the child only
        // had the immutable snapshot, before its HWND was ready.
        started = 0;
        Theme();
        if (focusPending && GetFocus() == frame) PostMessageW(child, FocusMessage, 0, 0);
        focusPending = false;
        RECT bounds;
        if (GetClientRect(frame, &bounds))
            SetWindowPos(child, nullptr, 0, 0, bounds.right, bounds.bottom,
                SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS);
    }

    static LRESULT CALLBACK Messages(HWND window, UINT msg, WPARAM w, LPARAM l, UINT_PTR id, DWORD_PTR ref) {
        auto view = (Preview*)ref;
        if (msg == ReadMessage) {
            view->AddRef();
            view->ReadNext((ULONG)w);
            view->Release();
            return 0;
        }
        if (msg == WM_NCDESTROY) {
            RemoveWindowSubclass(window, Messages, id);
            RemovePropW(window, FrameProperty);
            view->frame = nullptr;
            ++view->generation;
            view->reader.Stop();
            view->ReleaseInput();
        } else if (msg == WM_SIZE) {
            if (HWND child = view->reader.Child(window))
                SetWindowPos(child, nullptr, 0, 0, LOWORD(l), HIWORD(l),
                    SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS);
        } else if (msg == WM_TIMER && w == WatchChild) {
            view->AddRef();
            view->CheckChild();
            view->Release();
            return 0;
        }
        return DefSubclassProc(window, msg, w, l);
    }
};

struct Factory final : IClassFactory {
    const bool fileOnly;
    constexpr explicit Factory(bool file) : fileOnly(file) {}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** out) override {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (id != IID_IUnknown && id != IID_IClassFactory) return E_NOINTERFACE;
        *out = static_cast<IClassFactory*>(this);
        AddRef();
        return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { InterlockedIncrement(&locks); return 2; }
    ULONG STDMETHODCALLTYPE Release() override { InterlockedDecrement(&locks); return 1; }
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID id, void** out) override {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        auto preview = new Preview(fileOnly);
        if (!preview) return E_OUTOFMEMORY;
        HRESULT result = preview->QueryInterface(id, out);
        preview->Release();
        return result;
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL hold) override {
        if (hold) AddRef(); else Release();
        return S_OK;
    }
};
static Factory factory(false), fileFactory(true);

extern "C" BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) module = instance;
    return TRUE;
}

STDAPI DllGetClassObject(REFCLSID clsid, REFIID id, void** out) {
    if (!out) return E_POINTER;
    *out = nullptr;
    if (clsid == FilePreviewClass) return fileFactory.QueryInterface(id, out);
    if (clsid != PreviewClass) return CLASS_E_CLASSNOTAVAILABLE;
    return factory.QueryInterface(id, out);
}

STDAPI DllCanUnloadNow() {
    return InterlockedCompareExchange(&locks, 0, 0) == 0 ? S_OK : S_FALSE;
}
