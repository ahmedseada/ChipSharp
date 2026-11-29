// ChipSharp runtime for the Espressif ESP32: the chip's first steps, before the variables are set up.
//
// The ROM has loaded the program into IRAM and DRAM and jumped to chipsharp_reset (xtensa_startup.S), which has set up
// the vectors, the stack and PS and calls chipsharp_chip_boot before it zeroes .bss: no variable may be used here, only
// the stack. The registers come from Espressif's SVD (esp32_registers.h, which ChipSharp.Chips writes from
// chips/esp32.json); the facts and their sources are in the target file, targets/chip/esp32.json.
//
//   1. The watchdogs a boot from flash leaves running would reset the chip: the ROM turns on the RTC watchdog's (RWDT,
//      RTC_CNTL) and timer group 0's (MWDT0) "flash boot protection" (ESP-IDF's bootloader_config_wdt). Each is stopped
//      as ESP-IDF's bootloader and HAL do it (hal/esp32 rwdt_ll.h, mwdt_ll.h): the WPROTECT register unlocked with its
//      key, WDT_EN and WDT_FLASHBOOT_MOD_EN cleared, WPROTECT locked again. Timer group 1's is stopped too, whatever a
//      program before this one left it as. The ESP32 has no super watchdog.
//   2. Core 1, the APP CPU, stays where the ROM leaves it: in reset (DPORT_APPCPU_CTRL_A's RESETTING) with its clock off
//      (DPORT_APPCPU_CTRL_B's CLKGATE_EN), which ESP-IDF's start_other_core undoes to start it; set again here, in case
//      a debugger or a program before this one let it run.
//
// The same steps serve behind ESP-IDF's second-stage bootloader, which has already switched off the flash boot
// protection and may run the RTC watchdog itself (CONFIG_BOOTLOADER_WDT_ENABLE): step 1 stops it too. The CPU's clock
// stays as it was found here: chipsharp_chip_init (esp32_runtime.c) puts it on the crystal; the interrupts stay masked
// until it turns them on. No ROM function is called, here or later.

#include "esp32_registers.h"

static void stop_timer_group_watchdog(volatile uint32_t *protect, volatile uint32_t *config)
{
    *protect = TIMG_WDT_WKEY_VALUE;
    *config &= ~(TIMG0_WDTCONFIG0_WDT_EN_MASK | TIMG0_WDTCONFIG0_WDT_FLASHBOOT_MOD_EN_MASK);
    *protect = 0;
}

void chipsharp_chip_boot(void)
{
    // the RTC watchdog
    RTC_CNTL_WDTWPROTECT = RTC_CNTL_WDT_WKEY_VALUE;
    RTC_CNTL_WDTCONFIG0 &= ~(RTC_CNTL_WDTCONFIG0_WDT_EN_MASK | RTC_CNTL_WDTCONFIG0_WDT_FLASHBOOT_MOD_EN_MASK);
    RTC_CNTL_WDTWPROTECT = 0;

    // the timer groups' (TIMG1 is derived from TIMG0: the same fields, at its own base)
    stop_timer_group_watchdog(&TIMG0_WDTWPROTECT, &TIMG0_WDTCONFIG0);
    stop_timer_group_watchdog(&TIMG1_WDTWPROTECT, &TIMG1_WDTCONFIG0);

    // core 1 held in reset, its clock off
    DPORT_APPCPU_CTRL_A |= DPORT_APPCPU_CTRL_A_APPCPU_RESETTING_MASK;
    DPORT_APPCPU_CTRL_B &= ~DPORT_APPCPU_CTRL_B_APPCPU_CLKGATE_EN_MASK;
}
