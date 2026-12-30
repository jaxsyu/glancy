#include "Bridge.h"
#include <wchar.h>

// No inherited Explorer handles other than the read-only snapshot. The
// renderer cannot start child processes or outlive a discarded request.
static bool Launch(HANDLE job, HANDLE input, HINSTANCE module, PROCESS_INFORMATION* child) noexcept {
    wchar_t folder[32768], path[32768], command[96];
    DWORD length = GetModuleFileNameW(module, folder, ARRAYSIZE(folder));
    if (!length || length >= ARRAYSIZE(folder)) return false;
    wchar_t* slash = wcsrchr(folder, L'\\');
    if (!slash) return false;
    slash[1] = 0;
    if (wcslen(folder) + 24 >= ARRAYSIZE(path)) return false;
    wcscpy(path, folder);
    wcscat(path, L"Glancy.Preview.exe");
    if (swprintf(command, ARRAYSIZE(command), L"Glancy.Preview.exe %llu", (unsigned long long)input) <= 0)
        return false;

    SIZE_T size = 0;
    InitializeProcThreadAttributeList(nullptr, 1, 0, &size);
    if (!size) return false;
    auto attributes = (LPPROC_THREAD_ATTRIBUTE_LIST)HeapAlloc(GetProcessHeap(), 0, size);
    if (!attributes) return false;
    bool started = false;
    if (InitializeProcThreadAttributeList(attributes, 1, 0, &size)) {
        STARTUPINFOEXW startup{};
        startup.StartupInfo.cb = sizeof(startup);
        startup.lpAttributeList = attributes;
        if (UpdateProcThreadAttribute(attributes, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST,
                &input, sizeof(input), nullptr, nullptr) &&
            CreateProcessW(path, command, nullptr, nullptr, TRUE,
                EXTENDED_STARTUPINFO_PRESENT | CREATE_SUSPENDED, nullptr, folder, &startup.StartupInfo, child)) {
            started = AssignProcessToJobObject(job, child->hProcess) &&
                ResumeThread(child->hThread) != (DWORD)-1;
            CloseHandle(child->hThread);
            if (!started) {
                TerminateProcess(child->hProcess, 1);
                CloseHandle(child->hProcess);
            }
        }
        DeleteProcThreadAttributeList(attributes);
    }
    HeapFree(GetProcessHeap(), 0, attributes);
    return started;
}

bool Reader::Start(HINSTANCE module, HANDLE section) noexcept {
    job = CreateJobObjectW(nullptr, nullptr);
    if (!job) return false;
    JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits{};
    auto& basic = limits.BasicLimitInformation;
    basic.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | JOB_OBJECT_LIMIT_ACTIVE_PROCESS |
        JOB_OBJECT_LIMIT_PROCESS_MEMORY;
    basic.ActiveProcessLimit = 1;
    limits.ProcessMemoryLimit = 384ull * 1024 * 1024;
    HANDLE input = nullptr;
    if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, &limits, sizeof(limits)) ||
        !DuplicateHandle(GetCurrentProcess(), section, GetCurrentProcess(), &input, FILE_MAP_READ, TRUE, 0)) {
        Stop();
        return false;
    }
    PROCESS_INFORMATION child{};
    bool success = Launch(job, input, module, &child);
    CloseHandle(input);
    if (!success) {
        Stop();
        return false;
    }
    process = child.hProcess;
    id = child.dwProcessId;
    return true;
}

void Reader::Stop() noexcept {
    if (job) CloseHandle(job);
    if (process) CloseHandle(process);
    process = job = nullptr;
    id = 0;
}

HWND Reader::Child(HWND parent) const noexcept {
    if (!process || WaitForSingleObject(process, 0) != WAIT_TIMEOUT) return nullptr;
    HWND child = GetWindow(parent, GW_CHILD);
    DWORD pid = 0;
    return child && GetWindowThreadProcessId(child, &pid) && pid == id ? child : nullptr;
}
