// ChipSharp runtime for the Espressif ESP32-C3: the chip's first steps, before the variables are set up.
//
// The ROM has loaded the program into SRAM1 and jumped to chipsharp_reset (riscv32_startup.S), which has set up gp and
// the stack and calls chipsharp_chip_boot before it zeroes .bss: no variable may be used here, only the stack. The
// registers come from Espressif's SVD (esp32c3_registers.h, which ChipSharp.Chips writes from chips/esp32c3.json); the
// facts and their sources are in the target file, targets/chip/esp32c3.json.
//
//   1. The watchdogs a boot from flash leaves running would reset the chip: the ROM turns on the RTC watchdog's (RWDT, in
//      RTC_CNTL) and timer group 0's (MWDT0) "flash boot protection" (ESP-IDF's bootloader_config_wdt), and the super
//      watchdog (SWD) runs from power-up. Each is stopped as the S3's runtime does it, with the same registers of RTC_CNTL
//      (at the C3's offsets): the WPROTECT register unlocked with its key, WDT_EN and WDT_FLASHBOOT_MOD_EN cleared,
//      WPROTECT locked again; the super watchdog, which has no off, feeds itself (SWD_AUTO_FEED_EN, esptool's
//      RTC_CNTL_SWD_AUTO_FEED_EN for the C3, bit 31). A timer group's config register is then taken over with
//      WDT_CONF_UPDATE_EN, as the C6's and the C3's mwdt_ll.h do ("Config registers are updated asynchronously").
//      Timer group 1's is stopped too, whatever a program before this one left it as.
//   2. The CPU on the crystal, undivided: PRE_DIV_CNT 0, then SOC_CLK_SEL 0 (XTAL), as ESP-IDF's
//      rtc_clk_cpu_freq_to_xtal does it for the C3 ("Need to set divider to 1 (reg. value 0) first"). The ROM leaves it
//      there; ESP-IDF's second-stage bootloader (the image as an app at 0x10000) leaves it on the PLL. Either way the CPU
//      and APB run at 40 MHz from here: the ADC's digital controller is clocked from APB. The PLL is left running: the
//      USB Serial/JTAG controller's PHY takes its 48 MHz from it (rtc_clk.c: "the 48MHz PHY clock is in-use by USB
//      Serial/JTAG").
//   3. The trap entry goes in vectored mode: mtvec = chipsharp_vector_table | 1 (the ROM's own mtvec is its table | 1;
//      ESP-IDF's vectors_intc.S), the table 256-byte aligned (riscv32_vectored.S, link.vectorAlign): an exception goes to
//      its first entry, CPU interrupt line n to entry n, each of which jumps to the one trap entry, chipsharp_trap, with
//      the line in mcause.
//
// Interrupts stay off: the chip's runtime sets SYSTIMER and INTC up and turns interrupts on in chipsharp_chip_init. No
// ROM function is called, here or later. mie is not named: the C3's core has none to set (esp32c3_chip.h).

#include "esp32c3_registers.h"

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
    RTC_CNTL_WDTWPROTECT = RTC_CNTL_WDT_WKEY_VALUE;
    RTC_CNTL_WDTCONFIG0 &= ~(RTC_CNTL_WDTCONFIG0_WDT_EN_MASK | RTC_CNTL_WDTCONFIG0_WDT_FLASHBOOT_MOD_EN_MASK);
    RTC_CNTL_WDTWPROTECT = 0;

    // the super watchdog
    RTC_CNTL_SWD_WPROTECT = RTC_CNTL_SWD_WKEY_VALUE;
    RTC_CNTL_SWD_CONF |= RTC_CNTL_SWD_CONF_SWD_AUTO_FEED_EN_MASK;
    RTC_CNTL_SWD_WPROTECT = 0;

    // the timer groups' (TIMG1 is derived from TIMG0: the same fields, at its own base)
    stop_timer_group_watchdog(&TIMG0_WDTWPROTECT, &TIMG0_WDTCONFIG0);
    stop_timer_group_watchdog(&TIMG1_WDTWPROTECT, &TIMG1_WDTCONFIG0);

    // the CPU on the crystal, undivided: the divider first, then the source
    SYSTEM_SYSCLK_CONF = (SYSTEM_SYSCLK_CONF & ~SYSTEM_SYSCLK_CONF_PRE_DIV_CNT_MASK) | SYSTEM_SYSCLK_CONF_PRE_DIV_CNT(0);
    SYSTEM_SYSCLK_CONF = (SYSTEM_SYSCLK_CONF & ~SYSTEM_SYSCLK_CONF_SOC_CLK_SEL_MASK) | SYSTEM_SYSCLK_CONF_SOC_CLK_SEL(0);

    // traps in vectored mode
    __asm__ volatile("csrw mtvec, %0" : : "r"((uint32_t)(uintptr_t)chipsharp_vector_table | 1u) : "memory");
}
