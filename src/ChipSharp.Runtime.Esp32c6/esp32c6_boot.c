// ChipSharp runtime for the Espressif ESP32-C6: the chip's first steps, before the variables are set up.
//
// The ROM has loaded the program into SRAM and jumped to chipsharp_reset (riscv32_startup.S), which has set up gp and
// the stack and calls chipsharp_chip_boot before it zeroes .bss: no variable may be used here, only the stack. The
// registers come from Espressif's SVD (esp32c6_registers.h, which ChipSharp.Chips writes from chips/esp32c6.json); the
// facts and their sources are in the target file, targets/chip/esp32c6.json.
//
//   1. The watchdogs a boot from flash leaves running would reset the chip: the ROM turns on the RTC watchdog's (RWDT,
//      LP_WDT) and timer group 0's (MWDT0) "flash boot protection" (ESP-IDF's bootloader_config_wdt), and the super
//      watchdog (SWD) runs from power-up. Each is stopped as the C5's runtime does it, with the same bits (the C6's SVD
//      names LP_WDT's registers WDTCONFIG0, WDTWPROTECT and SWD_CONF): the WPROTECT register unlocked with its key,
//      WDT_EN and WDT_FLASHBOOT_MOD_EN cleared (a timer group's config register then copied over with
//      WDT_CONF_UPDATE_EN: it is updated asynchronously), WPROTECT locked again; the super watchdog, which has no off,
//      feeds itself (SWD_AUTO_FEED_EN, bootloader_super_wdt_auto_feed). Timer group 1's is stopped too, whatever a
//      program before this one left it as.
//   2. The trap entry goes in vectored mode: mtvec = chipsharp_vector_table | 1 (ESP-IDF's interrupt_plic.h,
//      MTVEC_MODE_CSR 1), the table 256-byte aligned (riscv32_vectored.S, link.vectorAlign): an exception goes to its
//      first entry, CPU interrupt line n to entry n, each of which jumps to the one trap entry, chipsharp_trap, with the
//      line in mcause.
//
// The same steps serve both ways the program is started: the ROM's (the image at 0x0) and ESP-IDF's second-stage
// bootloader's (the image as an app at 0x10000: it has switched off the flash boot protection and runs the RTC watchdog
// itself, which step 1 stops as it would have the ROM's). Its registers, its mtvec, its CPU clock and its MMU and
// cache mapping are left alone or replaced: the reset handler sets sp and gp, step 2 mtvec, and the program touches no
// flash address.
//
// The CPU's clock stays as it was found, here and later; interrupts stay off: the chip's runtime sets SYSTIMER and
// PLIC_MX up and turns interrupts on in chipsharp_chip_init. No ROM function is called, here or later.

#include "esp32c6_registers.h"

// riscv32_vectored.S
extern char chipsharp_vector_table[];

static void stop_timer_group_watchdog(volatile uint32_t *protect, volatile uint32_t *config)
{
    *protect = TIMG_WDT_WKEY_VALUE;
    *config = (*config & ~(TIMG0_WDTCONFIG0_WDT_EN_MASK | TIMG0_WDTCONFIG0_WDT_FLASHBOOT_MOD_EN_MASK))
        | TIMG0_WDTCONFIG0_WDT_CONF_UPDATE_EN_MASK;
    *protect = 0;
}

void chipsharp_chip_boot(void)
{
    // the RTC watchdog
    LP_WDT_WDTWPROTECT = LP_WDT_WKEY_VALUE;
    LP_WDT_WDTCONFIG0 &= ~(LP_WDT_WDTCONFIG0_WDT_EN_MASK | LP_WDT_WDTCONFIG0_WDT_FLASHBOOT_MOD_EN_MASK);
    LP_WDT_WDTWPROTECT = 0;

    // the super watchdog
    LP_WDT_SWD_WPROTECT = LP_WDT_SWD_WKEY_VALUE;
    LP_WDT_SWD_CONF |= LP_WDT_SWD_CONF_SWD_AUTO_FEED_EN_MASK;
    LP_WDT_SWD_WPROTECT = 0;

    // the timer groups' (TIMG1 is derived from TIMG0: the same fields, at its own base)
    stop_timer_group_watchdog(&TIMG0_WDTWPROTECT, &TIMG0_WDTCONFIG0);
    stop_timer_group_watchdog(&TIMG1_WDTWPROTECT, &TIMG1_WDTCONFIG0);

    // traps in vectored mode
    __asm__ volatile("csrw mtvec, %0" : : "r"((uint32_t)(uintptr_t)chipsharp_vector_table | 1u) : "memory");
}
