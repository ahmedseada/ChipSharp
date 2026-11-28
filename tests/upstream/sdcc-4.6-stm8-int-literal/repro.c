#include <stdint.h>

void sink(uint32_t v);

volatile uint32_t in;

void f(void)
{
    uint32_t a = in;
    uint32_t b = a;
    sink(a - b);
}
