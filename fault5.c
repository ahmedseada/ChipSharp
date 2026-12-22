#include "io.h"
__attribute__((noinline)) u32 join(u32 x, u32 a, u32 high) { return x - ((high << 16) + (a & 0xFFFF) * 2); }
int main(void) { start(); hex(join(1000000, 40000, 5)); hex(join(1065535, 100, 5)); hex(join(65536, 0x12345, 0)); hex(join(0, 0x18000, 7)); return 0; }
