// ChipSharp runtime for the Espressif ESP32-C6: what this chip needs on top of the RISC-V runtime and the shared
// Espressif layer.
//
// Freestanding: no C library, no ESP-IDF, no ROM function, and no header but ChipSharp's hardware contract
// (chipsharp_hardware.h) and the chip's registers (esp32c6_registers.h, which ChipSharp.Chips writes from Espressif's
// SVD), which this file and the others of the esp32c6 runtime implement. The facts and their sources are in
// targets/chip/esp32c6.json; esp32c6_chip.h says how the interrupts are routed. The start-up, the pins, the delays, the
// clock and the registers are the shared layer's (src/ChipSharp.Runtime.Espressif, espressif_runtime.c: the same GPIO
// block, by name, and SYSTIMER as the C5's), with this chip's data (esp32c6_chip.h); what is the C6's alone is here:
//
//   chipsharp_c6_sleep, ..._wake       waiting for an interrupt without a race (esp32c6_chip.h): the shared layer's
//                                      esp_sleep and esp_wake on this RISC-V core
//
// The CPU clock. Two things can start this program, and the runtime leaves the CPU's clock as either leaves it: the
// ROM, which loads the image from flash offset 0x0 and leaves the CPU on the 40 MHz crystal (PCR_SYSCLK_CONF.SOC_CLK_SEL
// 0); or ESP-IDF's second-stage bootloader (Wokwi, a board with its factory bootloader: the image as an app at 0x10000),
// which puts the CPU at CONFIG_BOOTLOADER_CPU_CLK_FREQ_MHZ, 80 MHz on the C6 (components/bootloader/Kconfig.projbuild:
// "default 80"), and leaves it there. Nothing below depends on the CPU's frequency (SYSTIMER, the UART and the buses
// run from the crystal), so both work alike, and the board's "clockHz" is the ROM's 40000000 (the build takes no other
// value: Esp32c6Runtime.CheckClock). ESP-IDF's app raises the CPU to 160 MHz only after pmu_init
// (components/esp_hw_support/port/esp32c6/pmu_init.c), which this runtime does not do; so it does not raise it.
//
// The USB Serial/JTAG controller's PHY runs on a clock from the PLL, as on the C5 (ESP-IDF's usb_serial_jtag_ll.h for
// the C6: USB_SERIAL_JTAG_LL_PHY_DEPENDS_ON_BBPLL); this runtime never powers the PLL down and never changes the CPU's
// clock source, so the console keeps working as the ROM left it.

#include "chipsharp_hardware.h"
#include "esp32c6_chip.h"

// The CSRs: mepc (to restart a wait)
#define CSR_MEPC "0x341"

// ---- Waiting for an interrupt ------------------------------------------------------------------------------------

// A core that checks "is the interrupt I wait for here yet?" and then executes wfi can be interrupted in between: the
// handler runs, and the wfi that follows sleeps until an interrupt that may never come. A RISC-V core has no event
// register (the Cortex-M's WFE) to make that wfi return, so the handler that ends the wait finds out whether it
// interrupted the check or the wfi itself (mepc between the two labels: the wfi has not run) and sets mepc back to the
// check. The check and the wfi are these two instructions and a branch, in assembly so that nothing is put between them.
__asm__(
    "    .section .text.chipsharp_c6_sleep, \"ax\", @progbits\n"
    "    .global chipsharp_c6_sleep\n"
    "    .type chipsharp_c6_sleep, @function\n"
    "    .global chipsharp_c6_sleep_check\n"
    "    .global chipsharp_c6_sleep_wfi\n"
    "    .balign 4\n"
    "chipsharp_c6_sleep:\n"
    "chipsharp_c6_sleep_check:\n"
    "    lw t0, 0(a0)\n"
    "    bnez t0, 1f\n"
    "chipsharp_c6_sleep_wfi:\n"
    "    wfi\n"
    "1:  ret\n"
    "    .size chipsharp_c6_sleep, . - chipsharp_c6_sleep\n");

extern char chipsharp_c6_sleep_check[];
extern char chipsharp_c6_sleep_wfi[];

void chipsharp_c6_wake(volatile unsigned int *woken)
{
    *woken = 1;
    unsigned int pc;
    __asm__ volatile("csrr %0, " CSR_MEPC : "=r"(pc));
    if (pc >= (unsigned int)(__UINTPTR_TYPE__)chipsharp_c6_sleep_check && pc <= (unsigned int)(__UINTPTR_TYPE__)chipsharp_c6_sleep_wfi)
    {
        __asm__ volatile("csrw " CSR_MEPC ", %0" : : "r"((unsigned int)(__UINTPTR_TYPE__)chipsharp_c6_sleep_check));
    }
}
