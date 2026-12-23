// The part of a C library that OpenThread, mbedTLS and the nRF52840's radio driver use, for a build with no C library
// (-ffreestanding). They are compiled where they are, so each header of the C library's they include (<string.h>,
// <stdio.h>, <stdlib.h>, <ctype.h>, <errno.h>, <inttypes.h>, <assert.h>, <time.h>) is a file of that name in the build's
// folder that includes this one (src/ChipSharp.Abstractions/OpenThreadSources.cs). <stddef.h>, <stdint.h>, <stdarg.h>,
// <stdbool.h> and <limits.h> are the compiler's own.
//
// Declared here is what their files name; defined, in chipsharp_openthread_libc.c and the chip's runtime (memcpy,
// memmove, memset and memcmp), what the program then has of it. A call of anything else fails when the program is linked.
#ifndef CHIPSHARP_OPENTHREAD_LIBC_H
#define CHIPSHARP_OPENTHREAD_LIBC_H

#include <stdarg.h>
#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

// string.h
void *memcpy(void *__restrict to, const void *__restrict from, size_t count);
void *memmove(void *to, const void *from, size_t count);
void *memset(void *to, int value, size_t count);
int memcmp(const void *a, const void *b, size_t count);
void *memchr(const void *from, int value, size_t count);
size_t strlen(const char *text);
size_t strnlen(const char *text, size_t most);
int strcmp(const char *a, const char *b);
int strncmp(const char *a, const char *b, size_t most);
char *strcpy(char *__restrict to, const char *__restrict from);
char *strncpy(char *__restrict to, const char *__restrict from, size_t count);
char *strchr(const char *text, int letter);
char *strrchr(const char *text, int letter);
char *strstr(const char *text, const char *part);

// ctype.h: ASCII's
int isdigit(int letter);
int isspace(int letter);
int isprint(int letter);
int iscntrl(int letter);
int tolower(int letter);
int toupper(int letter);

// stdio.h: text into memory; there is no file and no console here
typedef struct chipsharp_openthread_file FILE;
int snprintf(char *__restrict to, size_t room, const char *__restrict format, ...) __attribute__((format(printf, 3, 4)));
int vsnprintf(char *__restrict to, size_t room, const char *__restrict format, va_list values)
    __attribute__((format(printf, 3, 0)));

// stdlib.h: no heap (OpenThread and mbedTLS take memory from OpenThread's own), and no random numbers of the C library's:
// keys come from the chip's generator (otPlatEntropyGet)
__attribute__((noreturn)) void abort(void);
__attribute__((noreturn)) void exit(int code);
void *calloc(size_t count, size_t size);
void free(void *memory);
static inline void srand(unsigned seed) { (void)seed; }

// errno.h
extern int errno;

// time.h
typedef long long time_t;

// assert.h: without the file's name and line, so that the folder the sources are in is never in a program
__attribute__((noreturn)) void chipsharp_openthread_assert(void);
#ifdef NDEBUG
#define assert(condition) ((void)0)
#else
#define assert(condition) ((condition) ? (void)0 : chipsharp_openthread_assert())
#endif

#ifdef __cplusplus
}
#endif

// inttypes.h: clang's uint32_t is an unsigned long on these chips
#define PRIu8 "u"
#define PRIu16 "u"
#define PRIu32 "lu"
#define PRIx32 "lx"
#define PRId32 "ld"
#define PRIu64 "llu"
#define PRIx64 "llx"
#define PRId64 "lld"

#endif
