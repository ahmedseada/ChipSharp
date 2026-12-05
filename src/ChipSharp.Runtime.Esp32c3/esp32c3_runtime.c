// ChipSharp runtime for the Espressif ESP32-C3: what this chip needs on top of the RISC-V runtime and the shared
// Espressif layer.
//
// Freestanding: no C library, no ESP-IDF, no ROM function, and no header but ChipSharp's hardware contract
// (chipsharp_hardware.h) and the chip's registers (esp32c3_registers.h, which ChipSharp.Chips writes from Espressif's
// SVD), which this file and the others of the esp32c3 runtime implement. The facts and their sources are in
// targets/chip/esp32c3.json; esp32c3_chip.h says how the interrupts are routed. The start-up, the pins, the delays, the
// clock and the registers are the shared layer's (src/ChipSharp.Runtime.Espressif, espressif_runtime.c: the same GPIO
// block, by name, and SYSTIMER as the C5's, the S3's and the C6's), with this chip's data (esp32c3_chip.h); what is the
// C3's alone is here:
//
//   chipsharp_c3_sleep, ..._wake       waiting for an interrupt without a race (esp32c3_chip.h): the shared layer's
//                                      esp_sleep and esp_wake on this RISC-V core, the C6's way
//
// The CPU clock. Two things can start this program: the ROM, which loads the image from flash offset 0x0 and leaves the
// CPU on the 40 MHz crystal; or ESP-IDF's second-stage bootloader (Wokwi, a board with its factory bootloader: the image
// as an app at 0x10000), which leaves it on the PLL. The start-up puts it on the crystal, undivided, either way
// (esp32c3_boot.c), so the board's "clockHz" is 40000000 (the build takes no other value: Esp32c3Runtime.CheckClock).
// SYSTIMER, the UART, I2C, SPI and the LEDC run from the crystal and the ADC's digital controller from APB, which is the
// CPU's 40 MHz then.
//
// The USB Serial/JTAG controller's PHY runs on a clock from the PLL (esp_hw_support's port/esp32c3/rtc_clk.c: "the 48MHz
// PHY clock is in-use by USB Serial/JTAG"); this runtime never powers the PLL down, so the console keeps working.

#include "chipsharp_hardware.h"
#include "esp32c3_chip.h"

// The CSRs: mepc (to restart a wait)
#define CSR_MEPC "0x341"

// ---- Waiting for an interrupt ------------------------------------------------------------------------------------

// A core that checks "is the interrupt I wait for here yet?" and then executes wfi can be interrupted in between: the
// handler runs, and the wfi that follows sleeps until an interrupt that may never come. A RISC-V core has no event
// register (the Cortex-M's WFE) to make that wfi return, so the handler that ends the wait finds out whether it
// interrupted the check or the wfi itself (mepc between the two labels: the wfi has not run) and sets mepc back to the
// check. The check and the wfi are these two instructions and a branch, in assembly so that nothing is put between them.
__asm__(
    "    .section .text.chipsharp_c3_sleep, \"ax\", @progbits\n"
    "    .global chipsharp_c3_sleep\n"
    "    .type chipsharp_c3_sleep, @function\n"
    "    .global chipsharp_c3_sleep_check\n"
    "    .global chipsharp_c3_sleep_wfi\n"
    "    .balign 4\n"
    "chipsharp_c3_sleep:\n"
    "chipsharp_c3_sleep_check:\n"
    "    lw t0, 0(a0)\n"
    "    bnez t0, 1f\n"
    "chipsharp_c3_sleep_wfi:\n"
    "    wfi\n"
    "1:  ret\n"
    "    .size chipsharp_c3_sleep, . - chipsharp_c3_sleep\n");

extern char chipsharp_c3_sleep_check[];
extern char chipsharp_c3_sleep_wfi[];

void chipsharp_c3_wake(volatile unsigned int *woken)
{
    *woken = 1;
    unsigned int pc;
    __asm__ volatile("csrr %0, " CSR_MEPC : "=r"(pc));
    if (pc >= (unsigned int)(__UINTPTR_TYPE__)chipsharp_c3_sleep_check && pc <= (unsigned int)(__UINTPTR_TYPE__)chipsharp_c3_sleep_wfi)
    {
        __asm__ volatile("csrw " CSR_MEPC ", %0" : : "r"((unsigned int)(__UINTPTR_TYPE__)chipsharp_c3_sleep_check));
    }
}
