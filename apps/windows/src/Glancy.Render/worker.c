#include "engine.h"
#include <stdlib.h>
#include <windows.h>

static HANDLE inherited(const char *text) {
    char *end;
    unsigned long long value = strtoull(text, &end, 10);
    return *end == 0 && value && value < UINTPTR_MAX ? (HANDLE)(uintptr_t)value : NULL;
}

int main(int argc, char **argv) {
    // Three inherited handles, no path, source, URL or arbitrary program.
    if (argc != 4) return 2;
    HANDLE mapping = inherited(argv[1]);
    HANDLE input = inherited(argv[2]);
    HANDLE output = inherited(argv[3]);
    if (!mapping || !input || !output) return 2;
    BOOL in_job = FALSE;
    if (!IsProcessInJob(GetCurrentProcess(), NULL, &in_job) || !in_job) return 3;
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX);
    PROCESS_MITIGATION_DYNAMIC_CODE_POLICY policy = { .ProhibitDynamicCode = 1 };
    if (!SetProcessMitigationPolicy(ProcessDynamicCodePolicy, &policy, sizeof policy)) return 3;
    Request *request = MapViewOfFile(mapping, FILE_MAP_WRITE, 0, 0, sizeof(Request));
    CloseHandle(mapping);
    if (!request) return 4;
    int status = 0;
    for (;;) {
        DWORD wait = WaitForSingleObject(input, 8000);
        if (wait == WAIT_TIMEOUT) break;
        if (wait != WAIT_OBJECT_0) { status = 5; break; }
        int count = render(request);
        request->length = count;
        if (!SetEvent(output)) { status = 5; break; }
    }
    release_engines();
    UnmapViewOfFile(request);
    CloseHandle(input);
    CloseHandle(output);
    return status;
}
