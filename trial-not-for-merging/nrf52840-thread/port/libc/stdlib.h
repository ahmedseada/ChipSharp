#pragma once
#include <stddef.h>
#ifdef __cplusplus
extern "C" {
#endif
__attribute__((noreturn)) void abort(void);
__attribute__((noreturn)) void exit(int code);
void *calloc(size_t n, size_t size);
void free(void *p);
static inline void srand(unsigned seed) { (void)seed; } // nothing here calls rand
#ifdef __cplusplus
}
#endif
