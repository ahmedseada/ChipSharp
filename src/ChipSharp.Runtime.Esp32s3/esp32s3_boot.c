// ChipSharp runtime for the Espressif ESP32-S3: the chip's first steps, before the variables are set up.
//
// The ROM has loaded the program into SRAM1 and jumped to chipsharp_reset (xtensa_startup.S), which has set up the
// vectors, the stack and PS and calls chipsharp_chip_boot before it zeroes .bss: no variable may be used here, only the
// stack. The registers come from Espressif's SVD (esp32s3_registers.h, which ChipSharp.Chips writes from
// chips/esp32s3.json); the facts and their sources are in the target file, targets/chip/esp32s3.json.
//
//   1. The watchdogs a boot from flash leaves running would reset the chip: the ROM turns on the RTC watchdog's (RWDT,
//      RTC_CNTL) and timer group 0's (MWDT0) "flash boot protection" (ESP-IDF's bootloader_config_wdt), and the super
//      watchdog (SWD) runs from power-up. Each is stopped as ESP-IDF's bootloader and HAL do it (hal/esp32s3 rwdt_ll.h,
//      mwdt_ll.h; bootloader_esp32s3.c): the WPROTECT register unlocked with its key, WDT_EN and WDT_FLASHBOOT_MOD_EN
//      cleared, WPROTECT locked again; the super watchdog, which has no off, feeds itself (SWD_AUTO_FEED_EN,
//      bootloader_super_wdt_auto_feed). Timer group 1's is stopped too, whatever a program before this one left it as.
//   2. Core 1 stays where the ROM leaves it: in reset (SYSTEM_CORE_1_CONTROL_0's RESETING) with its clock off
//      (CLKGATE_EN), which ESP-IDF's start_other_core undoes to start it; set again here, in case a debugger or a
//      program before this one let it run.
//
// The same steps serve behind ESP-IDF's second-stage bootloader, which has already switched off the flash boot
// protection, may run the RTC watchdog itself (CONFIG_BOOTLOADER_WDT_ENABLE) and has the super watchdog feed itself.
// The CPU's clock stays as it was found; the interrupts stay masked: the chip's runtime turns them on in
// chipsharp_chip_init. No ROM function is called, here or later.

#include "esp32s3_registers.h"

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

    // the super watchdog
    RTC_CNTL_SWD_WPROTECT = RTC_CNTL_SWD_WKEY_VALUE;
    RTC_CNTL_SWD_CONF |= RTC_CNTL_SWD_CONF_SWD_AUTO_FEED_EN_MASK;
    RTC_CNTL_SWD_WPROTECT = 0;

    // the timer groups' (TIMG1 is derived from TIMG0: the same fields, at its own base)
    stop_timer_group_watchdog(&TIMG0_WDTWPROTECT, &TIMG0_WDTCONFIG0);
    stop_timer_group_watchdog(&TIMG1_WDTWPROTECT, &TIMG1_WDTCONFIG0);

    // core 1 held in reset, its clock off
    SYSTEM_CORE_1_CONTROL_0 |= SYSTEM_CORE_1_CONTROL_0_CONTROL_CORE_1_RESETING_MASK;
    SYSTEM_CORE_1_CONTROL_0 &= ~SYSTEM_CORE_1_CONTROL_0_CONTROL_CORE_1_CLKGATE_EN_MASK;
}
