// ChipSharp runtime for the Raspberry Pi RP2350: the PSRAM on the QMI's chip select 1, as the heap (rp2350_psram.c),
// for a board whose "link.heap" starts at 0x11000000 (the Pimoroni Pico Plus 2, "pico-plus2"). Rp2350Runtime adds this
// header to such a board's programs that use the heap, and only to them: its presence is the build's marker, which
// rp2350_storage.c looks for (__has_include), so that only those programs' flash writes keep the PSRAM as it was. Every
// other program's objects are what they were.
//
// The registers, by hand from the RP2350 datasheet (build f6dffdf503a8: 12.14.6, QMI's list of registers; 4.4.1 and
// 4.4.1.1, the XIP cache and its maintenance; 9.11.1 and 9.11.3, IO_BANK0 and PADS_BANK0) and pico-sdk 2.2.0's
// hardware_regs (qmi.h, xip.h, io_bank0.h, pads_bank0.h); a test checks each address against Raspberry Pi's SVD
// (chips/svd/RP2350.svd), as rp2350_chip.h's are.
//
// What a flash write does to the PSRAM (rp2350_storage.c's flash_op, interrupts off, from RAM), and what this header gives
// it so that the heap survives one:
//   - The bootrom's flash_flush_cache invalidates every line of the XIP cache (datasheet 5.4.8.8), the PSRAM's dirty lines
//     too: their writes would be lost. So the cache is cleaned first, every line by set/way (4.4.1.1, operation 0x1),
//     through the top 16 KB of the maintenance window, 0x1bffc000-0x1bffffff, which no QMI address aliases: erratum
//     RP2350-E11 (datasheet D.10.1) sets a cleaned line's tag to the maintenance write's address bits 25:13, and a tag
//     outside the QMI's 32 MB can never hit. pico-sdk 2.2.0's xip_cache_clean_all (hardware_xip_cache/xip_cache.c lines
//     88-94) and MicroPython v1.27.0's begin_critical_flash_section (ports/rp2/rp2_flash.c lines 177-186) do the same.
//   - The bootrom's flash_exit_xip sets the QMI's window 1 to a plain 03h serial read (pico-sdk 2.2.0's
//     hardware_flash/flash.c lines 106-115: "The RP2350 ROM sets QMI to a clean (03h read) configuration during
//     flash_exit_xip()"); it sends the XIP exit sequence to chip select 1 only when FLASH_DEVINFO names a GPIO for it
//     (datasheet 5.4.8.7), which ChipSharp never sets, so the PSRAM stays in QPI. So window 1's registers are saved
//     before and put back after, as pico-sdk's flash_rp2350_save_qmi_cs1 and _restore_qmi_cs1 do (flash.c lines 94-125;
//     all five here, and XIP_CTRL, which keeps WRITABLE_M1).

#ifndef RP2350_PSRAM_H
#define RP2350_PSRAM_H

#include "rp2350_chip.h"

// ---- The QMI (datasheet 12.14.6; pico-sdk's qmi.h) ---------------------------------------------------------------

#define QMI_DIRECT_CSR 0x400d0000u
#define QMI_DIRECT_TX 0x400d0004u
#define QMI_DIRECT_RX 0x400d0008u
#define QMI_M1_TIMING 0x400d0020u
#define QMI_M1_RFMT 0x400d0024u
#define QMI_M1_RCMD 0x400d0028u
#define QMI_M1_WFMT 0x400d002cu
#define QMI_M1_WCMD 0x400d0030u

// DIRECT_CSR (Table 1403): EN, BUSY, ASSERT_CS1N, TXEMPTY, CLKDIV (bits 29:22)
#define QMI_DIRECT_EN (1u << 0)
#define QMI_DIRECT_BUSY (1u << 1)
#define QMI_DIRECT_ASSERT_CS1N (1u << 3)
#define QMI_DIRECT_TXEMPTY (1u << 11)
#define QMI_DIRECT_CLKDIV(divisor) ((u32)(divisor) << 22)

// DIRECT_TX (Table 1404): NOPUSH (no RX FIFO entry for this one), OE (drive the data lines: quad), IWIDTH quad
#define QMI_TX_NOPUSH (1u << 20)
#define QMI_TX_OE (1u << 19)
#define QMI_TX_QUAD (2u << 16)

// ---- GPIO47, the B's (datasheet 9.11.1, 9.11.3; pico-sdk's io_bank0.h, pads_bank0.h) ------------------------------

#define IO_BANK0_GPIO47_CTRL 0x4002817cu
#define PADS_BANK0_GPIO47 0x400380c0u

// ---- XIP_CTRL (datasheet 4.4; pico-sdk's xip.h) ------------------------------------------------------------------

#define XIP_CTRL_CTRL 0x400c8000u
// CTRL.WRITABLE_M1: writes to window 1 allowed ("XIP memory is read-only by default", Table 1414)
#define XIP_CTRL_WRITABLE_M1 (1u << 11)

// ---- The XIP cache's maintenance (datasheet 4.4.1.1) -------------------------------------------------------------

// The cache maintenance mirror of the 26-bit XIP space; the top 16 KB of it, where no QMI address can alias
// (RP2350-E11); 2048 lines of 8 bytes (two ways of 8 KB: bit 13 the way, bits 12-3 the line)
#define XIP_MAINTENANCE_TOP 0x1bffc000u
#define XIP_CACHE_LINES 2048u
#define XIP_CACHE_LINE 8u
#define XIP_CLEAN_BY_SET_WAY 1u

// ---- What a flash write keeps (rp2350_storage.c) -----------------------------------------------------------------

// Window 1's registers and XIP_CTRL, as the PSRAM's bring-up left them
typedef struct
{
    u32 timing, rfmt, rcmd, wfmt, wcmd, xip_ctrl;
} rp2350_psram_window;

// Before the bootrom's flash functions: the PSRAM's writes the cache holds written out to it, and window 1's registers
// kept. Inlined into the caller, which runs from RAM.
static inline __attribute__((always_inline)) void rp2350_psram_before_flash(rp2350_psram_window *window)
{
    for (u32 line = 0; line < XIP_CACHE_LINES; line++)
    {
        *(volatile unsigned char *)(XIP_MAINTENANCE_TOP + line * XIP_CACHE_LINE + XIP_CLEAN_BY_SET_WAY) = 0;
    }

    __asm__ volatile("dsb\n\tisb" ::: "memory");
    window->timing = REG(QMI_M1_TIMING);
    window->rfmt = REG(QMI_M1_RFMT);
    window->rcmd = REG(QMI_M1_RCMD);
    window->wfmt = REG(QMI_M1_WFMT);
    window->wcmd = REG(QMI_M1_WCMD);
    window->xip_ctrl = REG(XIP_CTRL_CTRL);
}

// After them, once XIP runs again: window 1 as it was, so the PSRAM, still in QPI, reads and writes as before.
static inline __attribute__((always_inline)) void rp2350_psram_after_flash(const rp2350_psram_window *window)
{
    REG(QMI_M1_TIMING) = window->timing;
    REG(QMI_M1_RFMT) = window->rfmt;
    REG(QMI_M1_RCMD) = window->rcmd;
    REG(QMI_M1_WFMT) = window->wfmt;
    REG(QMI_M1_WCMD) = window->wcmd;
    REG(XIP_CTRL_CTRL) = window->xip_ctrl;
}

#endif
