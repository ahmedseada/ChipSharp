#include "io.h"
typedef long long i64;
__attribute__((noinline)) u8 clamp(i64 w, u8 b) { return (w & ~(i64)b) > 0x7FFFFFFFFFFFFFFALL ? 0 : (u8)(w >> 48); }
int main(void) { start(); hex(clamp(0x0011223344556677LL, 1)); hex(clamp(-1, 1)); hex(clamp(0x7FFFFFFFFFFFFFFFLL, 0)); hex(clamp(0x7FFFFFFF00000000LL, 0)); return 0; }
