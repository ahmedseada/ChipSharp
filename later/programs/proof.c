// memcpy, memmove, memset over addresses, lengths and overlaps: the whole buffer after each case goes into a hash (the neighbours too), and is held
// against copies byte by byte; the PC runs it with its C library, a chip with the runtime's functions: the hashes must be the same
typedef unsigned int u32; typedef unsigned char u8; typedef __SIZE_TYPE__ size_t;
void *memcpy(void *, const void *, size_t); void *memmove(void *, const void *, size_t); void *memset(void *, int, size_t);
#ifdef PC
int printf(const char *, ...);
static void out(u32 v) { printf("%u\n", v & 0x7fffffff); }
int main(void)
#else
void ChipSharp_Runtime_WriteLineInt32(int);
static void out(u32 v) { ChipSharp_Runtime_WriteLineInt32((int)(v & 0x7fffffff)); }
int chipsharp_entry(void)
#endif
; 
#define N 232
static u8 a[N] __attribute__((aligned(8))), b[N] __attribute__((aligned(8))), c[N] __attribute__((aligned(8)));
static u32 cases, wrong, hash = 2166136261u;
static void *(*volatile cpy)(void *, const void *, size_t) = memcpy; static void *(*volatile mov)(void *, const void *, size_t) = memmove; static void *(*volatile fil)(void *, int, size_t) = memset;
static void fresh(u32 k) { for (u32 i = 0; i < N; i++) { a[i] = (u8)(i * 7 + k); b[i] = c[i] = (u8)(i * 13 + 5 + (k >> 3)); } }
static void judge(void *got, void *want) { u32 h = hash, bad = got != want; for (u32 i = 0; i < N; i++) { h = (h ^ b[i]) * 16777619u; bad |= b[i] ^ c[i]; } hash = h; cases++; wrong += bad != 0; }
static void bytes(volatile u8 *to, const volatile u8 *from, u32 n, int back) { if (back) while (n-- > 0) to[n] = from[n]; else for (u32 i = 0; i < n; i++) to[i] = from[i]; }
#ifdef __arm__
void __aeabi_memcpy(void *, const void *, size_t); void __aeabi_memcpy4(void *, const void *, size_t); void __aeabi_memcpy8(void *, const void *, size_t); void __aeabi_memmove(void *, const void *, size_t); void __aeabi_memmove4(void *, const void *, size_t); void __aeabi_memmove8(void *, const void *, size_t);
void __aeabi_memset(void *, size_t, int); void __aeabi_memset4(void *, size_t, int); void __aeabi_memset8(void *, size_t, int); void __aeabi_memclr(void *, size_t); void __aeabi_memclr4(void *, size_t); void __aeabi_memclr8(void *, size_t);
#endif
#ifdef PC
int main(void)
#else
int chipsharp_entry(void)
#endif
{
    for (u32 to = 0; to < 9; to++) for (u32 from = 0; from < 9; from++) for (u32 n = 0; n < 140; n++) { fresh(n); void *r = cpy(b + 40 + to, a + 20 + from, n); bytes(c + 40 + to, a + 20 + from, n, 0); judge(r, b + 40 + to); }
    out(cases); out(wrong); out(hash);
    for (int d = -40; d <= 40; d++) for (int from = 0; from < 5; from++) for (u32 n = 0; n < 100; n++) { fresh(n); void *r = mov(b + 60 + from + d, b + 60 + from, n); bytes(c + 60 + from + d, c + 60 + from, n, d > 0); judge(r, b + 60 + from + d); }
    out(cases); out(wrong); out(hash);
    for (u32 to = 0; to < 9; to++) for (u32 n = 0; n < 140; n++) for (int v = -1; v < 300; v += 43) { fresh(n); void *r = fil(b + 40 + to, v, n); for (u32 i = 0; i < n; i++) ((volatile u8 *)c)[40 + to + i] = (u8)v; judge(r, b + 40 + to); }
    out(cases); out(wrong); out(hash);
#ifdef __arm__
    u32 before = wrong;
    for (u32 n = 0; n < 60; n++) for (u32 k = 0; k < 8; k++) // the RTABI's names, with the addresses each promises; a value of more than a byte
    {
        fresh(n); __aeabi_memcpy(b + 40 + k, a + 20, n); bytes(c + 40 + k, a + 20, n, 0); judge(0, 0); fresh(n); __aeabi_memcpy4(b + 40, a + 20, n); bytes(c + 40, a + 20, n, 0); judge(0, 0); fresh(n); __aeabi_memcpy8(b + 40, a + 24, n); bytes(c + 40, a + 24, n, 0); judge(0, 0);
        fresh(n); __aeabi_memmove(b + 40 + k, b + 42, n); bytes(c + 40 + k, c + 42, n, k > 2); judge(0, 0); fresh(n); __aeabi_memmove4(b + 40, b + 44, n); bytes(c + 40, c + 44, n, 0); judge(0, 0); fresh(n); __aeabi_memmove8(b + 48, b + 40, n); bytes(c + 48, c + 40, n, 1); judge(0, 0);
        fresh(n); __aeabi_memset(b + 40 + k, n, 0x1234 + (int)k); for (u32 i = 0; i < n; i++) ((volatile u8 *)c)[40 + k + i] = (u8)(0x34 + k); judge(0, 0); fresh(n); __aeabi_memset4(b + 44, n, -7); __aeabi_memset8(c + 48, 0, 1); for (u32 i = 0; i < n; i++) ((volatile u8 *)c)[44 + i] = (u8)-7; judge(0, 0); fresh(n); __aeabi_memset8(b + 48, n, 9); for (u32 i = 0; i < n; i++) ((volatile u8 *)c)[48 + i] = 9; judge(0, 0);
        fresh(n); __aeabi_memclr(b + 40 + k, n); for (u32 i = 0; i < n; i++) ((volatile u8 *)c)[40 + k + i] = 0; judge(0, 0); fresh(n); __aeabi_memclr4(b + 44, n); for (u32 i = 0; i < n; i++) ((volatile u8 *)c)[44 + i] = 0; judge(0, 0); fresh(n); __aeabi_memclr8(b + 48, n); for (u32 i = 0; i < n; i++) ((volatile u8 *)c)[48 + i] = 0; judge(0, 0);
    }
    out(cases); out(wrong - before);
#endif
    return 0;
}
