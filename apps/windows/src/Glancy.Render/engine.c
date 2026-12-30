// The only programs the worker can compile are these three build-time
// resources. No JS standard library modules, host objects or module loader.
#include "engine.h"
#include "quickjs.h"
#include <string.h>
#ifdef _WIN32
#include <windows.h>
static uint64_t now_ms(void) { return GetTickCount64(); }
#else
#include <time.h>
static uint64_t now_ms(void) {
    struct timespec t;
    clock_gettime(CLOCK_MONOTONIC, &t);
    return (uint64_t)t.tv_sec * 1000 + t.tv_nsec / 1000000;
}
#endif

static const char prism[] = {
#embed "../../../macos/ThirdParty/Prism/Prism.min.js" suffix(,)
0 };
static const char tokenizer[] = {
#embed "../../../macos/Sources/Syntax/Tokenizer.js" suffix(,)
0 };
static const char mermaid[] = {
#embed "../../../macos/ThirdParty/Mermaid/Mermaid.min.js" suffix(,)
0 };

typedef struct {
    JSRuntime *runtime;
    JSContext *context;
    JSValue entry;
    uint64_t deadline;
} Engine;

static Engine syntax, diagram;

static int interrupted(JSContext *ctx, void *opaque) {
    (void)ctx;
    return now_ms() >= ((Engine *)opaque)->deadline;
}

static int deny_dynamic(JSContext *ctx, const JSCompileInfo *info, void *opaque) {
    (void)info;
    (void)opaque;
    JS_ThrowTypeError(ctx, "Dynamic compilation disabled");
    return -1;
}

// Civil days must have the same length across DST and time zones.
static int utc(void *opaque, int64_t milliseconds) {
    (void)opaque;
    (void)milliseconds;
    return 0;
}

static void release_engine(Engine *vm) {
    if (vm->context) {
        JS_FreeValue(vm->context, vm->entry);
        JS_FreeContext(vm->context);
    }
    if (vm->runtime) JS_FreeRuntime(vm->runtime);
    memset(vm, 0, sizeof *vm);
}

void release_engines(void) {
    release_engine(&syntax);
    release_engine(&diagram);
}

static bool prepare(Engine *vm) {
    JSRuntimeOptions options = { .version = JS_RUNTIME_OPTIONS_VERSION, .timezone_offset = utc };
    vm->entry = JS_UNDEFINED;
    vm->deadline = now_ms() + 2000;
    JSRuntime *rt = vm->runtime = JS_NewRuntime3(&options);
    if (!rt) return false;
    JS_SetMemoryLimit(rt, (vm == &syntax ? 20 : 60) * 1024 * 1024);
    JS_SetMaxStackSize(rt, 640 * 1024);
    JS_SetCanBlock(rt, false);
    JS_SetInterruptHandler(rt, interrupted, vm);
    const JSDynamicCodeHooks hooks = { .ensure_can_compile = deny_dynamic };
    JS_SetDynamicCodeHooks(rt, &hooks, NULL);
    JSContext *ctx = vm->context = JS_NewContext(rt);
    if (!ctx) return false;
    if (vm == &syntax) {
        JSValue loaded = JS_Eval(ctx, prism, sizeof prism - 1, "Prism", JS_EVAL_TYPE_GLOBAL);
        if (JS_IsException(loaded)) return false;
        JS_FreeValue(ctx, loaded);
        vm->entry = JS_Eval(ctx, tokenizer, sizeof tokenizer - 1, "Tokenizer", JS_EVAL_TYPE_GLOBAL);
    } else {
        JSValue loaded = JS_Eval(ctx, mermaid, sizeof mermaid - 1, "Mermaid", JS_EVAL_TYPE_GLOBAL);
        if (JS_IsException(loaded)) return false;
        JS_FreeValue(ctx, loaded);
        JSContext *job;
        int remaining = 2048;
        while (JS_IsJobPending(rt)) {
            if (--remaining == 0 || interrupted(ctx, vm) || JS_ExecutePendingJob(rt, &job) < 0)
                return false;
        }
        JSValue global = JS_GetGlobalObject(ctx);
        vm->entry = JS_GetPropertyStr(ctx, global, "renderDiagram");
        JS_FreeValue(ctx, global);
    }
    return JS_IsFunction(ctx, vm->entry);
}

int render(Request *request) {
    uint32_t kind = request->kind, length = request->length, lang = request->language_length;
    if ((kind != TOKENIZE && kind != DIAGRAM) || !length || length > SOURCE_LIMIT ||
        lang > sizeof(request->language) || (kind == TOKENIZE) != (lang > 0)) return 0;
    Engine *vm = kind == TOKENIZE ? &syntax : &diagram;
    if (!vm->context && !prepare(vm)) {
        release_engine(vm);
        return 0;
    }
    JSContext *ctx = vm->context;
    vm->deadline = now_ms() + (kind == TOKENIZE ? 150 : 600);
    JSValue args[2] = { JS_UNDEFINED, JS_UNDEFINED };
    int n = 0;
    if (lang) args[n++] = JS_NewStringLen(ctx, request->language, lang);
    args[n++] = JS_NewStringLen(ctx, request->data, length);
    JSValue value = JS_EXCEPTION;
    if (!JS_HasException(ctx))
        value = JS_Call(ctx, vm->entry, JS_UNDEFINED, n, args);
    for (int i = 0; i < n; i++) JS_FreeValue(ctx, args[i]);
    int result = 0;
    if (JS_IsString(value)) {
        size_t size;
        const char *s = JS_ToCStringLen(ctx, &size, value);
        if (s && size > 0 && size <= (kind == TOKENIZE ? SYNTAX_LIMIT : DIAGRAM_LIMIT)) {
            memcpy(request->data, s, size);
            result = (int)size;
        }
        if (s) JS_FreeCString(ctx, s);
    }
    JS_FreeValue(ctx, value);
    if (!result || JS_HasException(ctx) || interrupted(ctx, vm) || JS_IsJobPending(vm->runtime)) {
        // Never let an exception or leftover task affect the next block.
        release_engine(vm);
        return 0;
    }
    return result;
}
