#include "io.h"
struct big { u8 b[N]; };
__attribute__((noinline)) static i32 sum(struct big *p) { i32 h = 0; for (u8 i = 0; i < N; i++) h = h * 3 + p->b[i]; return h; }
__attribute__((noinline)) static i32 deep(i32 n, struct big x) { x.b[n] = (u8)(n * 40); return n == 0 ? sum(&x) : deep(n - 1, x) + x.b[n] * 3 + sum(&x); }
int main(void) { struct big s; start(); for (u8 i = 0; i < N; i++) s.b[i] = (u8)(i * 3 + 3); hex((u32)deep(3, s)); return 0; }
