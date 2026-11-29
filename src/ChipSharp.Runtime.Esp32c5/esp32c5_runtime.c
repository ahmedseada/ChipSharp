// ChipSharp runtime for the Espressif ESP32-C5: what this chip needs on top of the RISC-V runtime and the shared
// Espressif layer.
//
// Freestanding: no C library, no ESP-IDF, no ROM function, and no header but ChipSharp's hardware contract
// (chipsharp_hardware.h) and the chip's registers (esp32c5_registers.h, which ChipSharp.Chips writes from Espressif's
// SVD), which this file and the others of the esp32c5 runtime implement. The facts and their sources are in
// targets/chip/esp32c5.json; esp32c5_chip.h says how the interrupts are routed. The start-up, the pins, the delays, the
// clock and the registers are the shared layer's (src/ChipSharp.Runtime.Espressif, espressif_runtime.c: the same GPIO
// block and SYSTIMER as the ESP32-S3's), with this chip's data (esp32c5_chip.h); what is the C5's alone is here:
//
//   chipsharp_c5_sleep, ..._wake       waiting for an interrupt without a race (esp32c5_chip.h): the shared layer's
//                                      esp_sleep and esp_wake on this RISC-V core
//
// The CPU clock. Two things can start this program, and the runtime leaves the CPU's clock as either leaves it: the
// ROM, which loads the image from flash offset 0x2000 and leaves the CPU on the crystal (PCR_SYSCLK_CONF.SOC_CLK_SEL 0,
// 48 MHz on the devkit); or ESP-IDF's second-stage bootloader (Wokwi, a devkit with its factory bootloader: the image as
// an app at 0x10000), whose bootloader_clock_configure (rtc_clk_init) has put the CPU at CONFIG_BOOTLOADER_CPU_CLK_FREQ_MHZ,
// 80 MHz on the C5 (components/bootloader/Kconfig.projbuild; rtc_clk_cpu_freq_mhz_to_config: PLL_F160M over 2, the AHB
// over 4), and leaves it there. Nothing below depends on the CPU's frequency (SYSTIMER, the UART and the buses run from
// the crystal), so both work alike, and the board's "clockHz" is the ROM's 48000000 (the build takes no other value:
// Esp32c5Runtime.CheckClock). ESP-IDF's app raises the CPU to 160 or 240 MHz only after pmu_init (esp_rtc_init, then
// esp_clk_init, in esp_system's cpu_start.c: the PMU's power states and the regulators' voltages from the eFuses,
// components/esp_hw_support/port/esp32c5/pmu_init.c), which this runtime does not do; so it does not raise it.
//
// The PLL. The USB Serial/JTAG controller's PHY runs on a 48 MHz clock from the 480 MHz BBPLL (TRM v1.1, 37.2: "If this
// PLL is disabled, the USB communication will cease to function", 37.5; ESP-IDF's usb_serial_jtag_ll.h for the C5:
// USB_SERIAL_JTAG_LL_PHY_DEPENDS_ON_BBPLL). The ROM prints its boot messages on that port by default (TRM 10.2.4, Table
// 10.2-5), so the PLL runs while the ROM boots, and the TRM has the port work "after boot-up ... without any specific
// setup" (37.5); that the ROM leaves it running when it jumps to this program is what a board has yet to show. The
// console needs it to keep running: ESP-IDF counts the USB Serial/JTAG controller as a user of the PLL
// (rtc_clk_bbpll_add_consumer, from usb_serial_jtag_connection_monitor.c) so that a CPU that leaves the PLL does not
// power it down (rtc_clk.c, rtc_clk_update_pll_state_on_cpu_src_switching_end). This runtime never powers the PLL down
// and never changes the CPU's clock source.
//
// What depends on a clock: the delays, the clock and the timer event on SYSTIMER (16 ticks a microsecond whatever the
// CPU runs at), UART0 on the crystal (the frequency PCR_SYSCLK_CONF says), USB on the PLL's 48 MHz. The CPU's frequency
// changes only how fast the program runs.

#include "chipsharp_hardware.h"
#include "esp32c5_chip.h"

// The CSRs: mepc (to restart a wait)
#define CSR_MEPC "0x341"

// ---- Waiting for an interrupt ------------------------------------------------------------------------------------

// A core that checks "is the interrupt I wait for here yet?" and then executes wfi can be interrupted in between: the
// handler runs, and the wfi that follows sleeps until an interrupt that may never come. A RISC-V core has no event
// register (the Cortex-M's WFE) to make that wfi return, so the handler that ends the wait finds out whether it
// interrupted the check or the wfi itself (mepc between the two labels: the wfi has not run) and sets mepc back to the
// check. The check and the wfi are these two instructions and a branch, in assembly so that nothing is put between them.
__asm__(
    "    .section .text.chipsharp_c5_sleep, \"ax\", @progbits\n"
    "    .global chipsharp_c5_sleep\n"
    "    .type chipsharp_c5_sleep, @function\n"
    "    .global chipsharp_c5_sleep_check\n"
    "    .global chipsharp_c5_sleep_wfi\n"
    "    .balign 4\n"
    "chipsharp_c5_sleep:\n"
    "chipsharp_c5_sleep_check:\n"
    "    lw t0, 0(a0)\n"
    "    bnez t0, 1f\n"
    "chipsharp_c5_sleep_wfi:\n"
    "    wfi\n"
    "1:  ret\n"
    "    .size chipsharp_c5_sleep, . - chipsharp_c5_sleep\n");

extern char chipsharp_c5_sleep_check[];
extern char chipsharp_c5_sleep_wfi[];

void chipsharp_c5_wake(volatile unsigned int *woken)
{
    *woken = 1;
    unsigned int pc;
    __asm__ volatile("csrr %0, " CSR_MEPC : "=r"(pc));
    if (pc >= (unsigned int)(__UINTPTR_TYPE__)chipsharp_c5_sleep_check && pc <= (unsigned int)(__UINTPTR_TYPE__)chipsharp_c5_sleep_wfi)
    {
        __asm__ volatile("csrw " CSR_MEPC ", %0" : : "r"((unsigned int)(__UINTPTR_TYPE__)chipsharp_c5_sleep_check));
    }
}
