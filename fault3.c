#include "io.h"
__attribute__((noinline)) static u32 mix(u32 x, u8 high) { u32 y = ((u32)high << 16) | 1488; return (x * 31 + y) * 31 ^ y; }
int main(void) { start(); hex(mix(1000, 1)); hex(mix(70000, 200)); return 0; }
