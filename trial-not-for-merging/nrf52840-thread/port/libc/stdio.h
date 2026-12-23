#pragma once
#include <stdarg.h>
#include <stddef.h>
#include <ctype.h>
#ifdef __cplusplus
extern "C" {
#endif
typedef struct chipsharp_file FILE;
int snprintf(char *__restrict to, size_t n, const char *__restrict format, ...) __attribute__((format(printf, 3, 4)));
int vsnprintf(char *__restrict to, size_t n, const char *__restrict format, va_list args) __attribute__((format(printf, 3, 0)));
#ifdef __cplusplus
}
#endif
