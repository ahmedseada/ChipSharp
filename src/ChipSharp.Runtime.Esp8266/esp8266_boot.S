// ChipSharp runtime for the Espressif ESP8266: the chip's first steps, chipsharp_chip_boot, which the call0 reset handler
// (xtensa_call0_startup.S) calls before anything else: before the variables are set up, and before any code in the flash
// runs, so this is in IRAM (.iram.text, the target's "link.ramCode") and uses no variable.
//
//   1. the hardware watchdog off: the ROM leaves it running (it resets the chip some seconds on unless fed), and the
//      program feeds it nowhere. WDT_CTL (0x60000900) bit 0 cleared: the RTOS SDK's eagle_soc.h (PERIPHS_WDT_BASEADDR,
//      WDT_CTL_ADDRESS 0, WDT_CTL_EN_MASK 0x1); esp-open-rtos's sdk_wdt_init clears the same bit to stop it.
//   2. the CPU at the bus's clock: DPORT_CTL_REG (0x3ff00014) bit 0, DPORT_CTL_DOUBLE_CLK, cleared (eagle_soc.h; the RTOS
//      SDK's startup.c sets it for 160 MHz and its bootloader clears it again), so that a soft reset from a program that ran
//      the CPU at twice the bus's clock finds it where the ROM leaves it after a power-on reset: CCOUNT, which the clock
//      and the delays count, counts the CPU's cycles.
//   3. the flash cache on, so that the code in the flash (the image's IROM part, at 0x40210000) can run: the ROM's
//      Cache_Read_Enable(0, 0, 1) at 0x40004678 (the NONOS SDK's eagle.rom.addr.v6.ld and the RTOS SDK's esp8266.rom.ld
//      give its address; esp-open-rtos's app_main.c calls it with these arguments), which maps the first megabyte of
//      the flash at 0x40200000 and gives IRAM's second 32 KB, 0x40108000-0x4010ffff, to the cache. The ROM's functions
//      are call0 functions: a2-a4 the arguments, a0 the return address, which this saves on the stack across the call.

    .section .iram.text.chipsharp_chip_boot, "ax"
    .literal_position
    .global chipsharp_chip_boot
    .type chipsharp_chip_boot, @function
    .align 4
chipsharp_chip_boot:
    movi a2, 0x60000900
    l32i a3, a2, 0
    movi a4, -2
    and a3, a3, a4
    s32i a3, a2, 0
    movi a2, 0x3ff00014
    l32i a3, a2, 0
    and a3, a3, a4
    s32i a3, a2, 0
    addi a1, a1, -16
    s32i a0, a1, 0
    movi a2, 0
    movi a3, 0
    movi a4, 1
    movi a5, 0x40004678
    callx0 a5
    l32i a0, a1, 0
    addi a1, a1, 16
    ret
    .size chipsharp_chip_boot, . - chipsharp_chip_boot
