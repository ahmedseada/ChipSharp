#include "io.h"
struct big { u8 b[N]; };
__attribute__((noinline)) static u32 sum(struct big s) { u32 h = 1; for (u8 i = 0; i < N; i++) h = h * 3 + s.b[i]; return h; }
int main(void) { struct big s; start(); for (u8 i = 0; i < N; i++) s.b[i] = (u8)(i * 7 + 1); hex(sum(s)); s.b[2] ^= 1; hex(sum(s)); return 0; }
