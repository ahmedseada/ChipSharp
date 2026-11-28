/* SDCC 4.6.0, STM8: a function with a struct parameter that returns a 64-bit value writes it through the struct's first
   bytes instead of the hidden result pointer. Expected on UART1: 12345678, 9abcdef0; uCsim prints other bytes.
   sdcc -mstm8 --out-fmt-ihx repro.c && ucsim_stm8 -t STM8S103 -q -S uart=1,out=uart.txt -G repro.ihx < NUL */
#include <stdint.h>
#define UART1_SR (*(volatile uint8_t *)0x5230)
#define UART1_DR (*(volatile uint8_t *)0x5231)
#define UART1_BRR1 (*(volatile uint8_t *)0x5232)
#define UART1_BRR2 (*(volatile uint8_t *)0x5233)
#define UART1_CR2 (*(volatile uint8_t *)0x5235)
static void put(uint8_t c) { while (!(UART1_SR & 0x80)) { } UART1_DR = c; }
static void out(uint32_t v) { for (int8_t i = 28; i >= 0; i -= 4) put("0123456789abcdef"[(uint8_t)(v >> i) & 15]); put('\n'); }
static void start(void) { UART1_BRR2 = 0; UART1_BRR1 = 1; UART1_CR2 = 8; }
static void end(void) { put('E'); put('N'); put('D'); put('\n'); while (!(UART1_SR & 0x40)) { } __asm__("sim\n halt"); }
struct A { uint8_t *data_; uint32_t length; };
static const uint8_t bytes[8] = { 0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC, 0xDE, 0xF0 };
static uint8_t *data(struct A a) { return a.data_; }
static uint64_t read64(struct A a)
{
    uint8_t *p = data(a);
    return *(uint64_t *)p;
}
int main(void)
{
    struct A a;
    uint64_t v;
    start();
    a.data_ = (uint8_t *)bytes;
    a.length = 8;
    v = read64(a);
    out((uint32_t)(v >> 32));
    out((uint32_t)v);
    end();
    return 0;
}
