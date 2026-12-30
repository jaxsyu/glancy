#pragma once
#include <stdint.h>

enum { TOKENIZE = 1, DIAGRAM = 2, SOURCE_LIMIT = 16384, SYNTAX_LIMIT = 32768, DIAGRAM_LIMIT = 262144 };

// One outstanding request on an anonymous, inherited mapping. The parent
// owns the mapping until the worker signals completion or is terminated.
typedef struct {
    uint32_t kind;
    uint32_t language_length;
    uint32_t length;
    char language[24];
    char data[DIAGRAM_LIMIT];
} Request;

int render(Request *request);
void release_engines(void);
