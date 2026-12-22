#include "io.h"
__attribute__((noinline)) static void third(const u32 *x, u16 y, u8 *out) { *out = (u8)((*x + y) >> 16); }
int main(void) { u32 x = 100000; u8 out; start(); third(&x, 60000, &out); hex(out); x = 65535; third(&x, 1, &out); hex(out); return 0; }
