typedef unsigned char u8; typedef __UINT16_TYPE__ u16; typedef __UINT32_TYPE__ u32; typedef __INT32_TYPE__ i32;
#ifdef __AVR__
#define REG(a) (*(volatile u8 *)(a))
static void put(u8 c) { while (!(REG(0xC0) & 0x20)) { } REG(0xC6) = c; }
static void start(void) { REG(0xC4) = 8; REG(0xC1) = 8; }
int main(void);
__attribute__((naked, used, section(".vectors"))) void _start(void) {
  __asm__ volatile("clr r1\n ldi r28, 0xFF\n ldi r29, 0x08\n out 0x3E, r29\n out 0x3D, r28\n call main\n cli\n sleep\n");
}
__attribute__((used)) u32 __mulsi3(u32 a, u32 b) { u32 r = 0; while (b) { if (b & 1) r += a; a <<= 1; b >>= 1; __asm__ volatile(""); } return r; }
void *memcpy(void *d, const void *s, unsigned n) { u8 *a = d; const u8 *b = s; while (n--) { *a++ = *b++; __asm__ volatile(""); } return d; }
void *memset(void *d, int c, unsigned n) { u8 *a = d; while (n--) { *a++ = (u8)c; __asm__ volatile(""); } return d; }
#else
#include <stdio.h>
static void put(u8 c) { putchar(c); }
static void start(void) { }
#endif
__attribute__((noinline)) static void hex(u32 v) { for (u8 i = 0; i < 8; i++) { u8 d = (u8)(v >> 28); put((u8)(d < 10 ? '0' + d : 'a' + d - 10)); v <<= 4; } put('\n'); }
