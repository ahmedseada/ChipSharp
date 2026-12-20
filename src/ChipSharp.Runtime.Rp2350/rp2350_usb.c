// ChipSharp runtime for the Raspberry Pi RP2350 (its Arm cores): the console on the chip's own USB port, for a board
// whose "consolePort" is "usb" (the board "rp2350-zero-usb": the RP2350-Zero's USB-C port is wired to the chip's USB, and
// the board has no USB-serial chip). Rp2350Runtime builds this file in then, and only then. Not yet tried on a real
// board.
//
// rp2040_usb.c at the RP2350's addresses, on the ARMv7-M base: the USB device is chipsharp_usb_cdc.c's CDC ACM function
// on chipsharp_rp2_usb.c's USB controller (USBCTRL, the RP2040's block at the same addresses: RP2350 datasheet 12.7,
// chips/svd/RP2350.svd); this file is what is the RP2350's, with what the ARMv7-M chips' USB files share compiled in its
// object (armv7m_usb.h: the masks, the console's waits, the time; armv7m_usb_console.h: the console's functions and the
// program's end):
//
//   rp2350_usb_start             from chipsharp_chip_init: PLL_USB at 48 MHz (rp2350_usb_pll_start), clk_usb from it,
//                                USBCTRL through a reset (RESETS bit 28), the controller set up (chipsharp_rp2_usb_start:
//                                its write of MAIN_CTRL also clears PHY_ISO, which isolates the PHY from reset on the
//                                RP2350, as TinyUSB's dcd_init's does), USBCTRL_IRQ (IRQ 14) on, the pull-up on D+
//   rp2350_usb_pll_start         PLL_USB at 12 MHz * 100 = 1200 MHz / 5 / 5 = 48 MHz (pico-sdk 2.2.0's, the RP2040's),
//                                once: rp2350_adc.c's clk_adc runs from it too
//   chipsharp_isr_irq14          USBCTRL_IRQ (datasheet 3.2, Table 95), which also wakes the console's waits
//   chipsharp_console_write,     Console.Write's bytes and the failures' messages (armv7m_console_failures.c), the
//   chipsharp_failure_write      latter sent before they return (armv7m_usb_console.h's)
//   ChipSharp_Runtime_ConsoleRead Console.Read: the next char the PC sent
//   rp2350_usb_before_halt       from chipsharp_before_halt (the program ended, or failed): what the console holds goes
//                                out, then the chip answers the PC for ever, its other interrupts off, so that the PC can
//                                still open the port at 1200 baud to reboot it into BOOTSEL (armv7m_usb_console.h's, on
//                                USBCTRL_IRQ and the shared driver)
//   rp2350_usb_fault             from the HardFault handler (rp2350_runtime.c) for a fault that is not the stack's: the
//                                outputs off (a program with PWM, rp2350_pwm.c), then the controller polled for ever (no
//                                interrupt preempts a HardFault; armv7m_usb_console.h's)
//
// The reboot into BOOTSEL (the 1200-baud touch): the pull-up off, 2 ms, then the bootrom's reboot (code 'RB', pico-sdk
// 2.2.0's ROM_FUNC_REBOOT) as pico-sdk's rom_reset_usb_boot calls it: flags REBOOT2_FLAG_REBOOT_TYPE_BOOTSEL (0x2) |
// REBOOT2_FLAG_NO_RETURN_ON_SUCCESS (0x100), a delay of 10 ms, no activity LED, both interfaces (the drive RP2350 and
// PICOBOOT) (boot/picoboot_constants.h); found with rom_table_lookup(code, RT_FLAG_FUNC_ARM_SEC, 0x0004: the core runs
// Secure), whose 16-bit pointer is at 0x16 (boot/bootrom_constants.h: BOOTROM_TABLE_LOOKUP_OFFSET on Arm).

#include "rp2350_chip.h"

#define RESET_USBCTRL (1u << 28)

#define CLOCKS_CLK_USB_CTRL 0x40010060u
#define CLOCKS_CLK_USB_DIV 0x40010064u
#define CLK_USB_AUXSRC_PLL_USB (0u << 5)

#define RP2350_IRQ_USBCTRL_IRQ 14u

#define ROM_TABLE_LOOKUP 0x16u
#define ROM_REBOOT ('R' | ('B' << 8))
#define RT_FLAG_FUNC_ARM_SEC 0x0004u
#define REBOOT2_FLAG_REBOOT_TYPE_BOOTSEL 0x2u
#define REBOOT2_FLAG_NO_RETURN_ON_SUCCESS 0x100u

// chipsharp_rp2_usb.c
void chipsharp_rp2_usb_start(void);
void chipsharp_rp2_usb_connect(void);
void chipsharp_rp2_usb_disconnect(void);
void chipsharp_rp2_usb_interrupt(void);
int chipsharp_rp2_usb_started(void);

// ---- Start-up ------------------------------------------------------------------------------------------------------

static u32 pll_usb_started;

// PLL_USB at 48 MHz (pico-sdk's pll_init), once; the USB console's and the analog inputs' clock (rp2350_adc.c).
void rp2350_usb_pll_start(void)
{
    if (pll_usb_started)
    {
        return;
    }

    rp2350_reset(RESET_PLL_USB);
    REG(PLL_USB_CS) = 1u;          // REFDIV
    REG(PLL_USB_FBDIV_INT) = 100u; // 12 MHz * 100 = 1200 MHz (the VCO's range: 750 to 1600 MHz)
    REG(PLL_USB_PWR + ALIAS_CLEAR) = PLL_PWR_PD | PLL_PWR_VCOPD;
    while ((REG(PLL_USB_CS) & PLL_LOCK) == 0)
    {
    }

    REG(PLL_USB_PRIM) = PLL_POSTDIVS(5u, 5u); // 1200 MHz / 25 = 48 MHz
    REG(PLL_USB_PWR + ALIAS_CLEAR) = PLL_PWR_POSTDIVPD;
    pll_usb_started = 1;
}

void rp2350_usb_start(void)
{
    rp2350_usb_pll_start();
    // clk_usb: PLL_USB, undivided, stopped while its source changes (it has no glitchless mux)
    REG(CLOCKS_CLK_USB_CTRL) = 0;
    REG(CLOCKS_CLK_USB_DIV) = CLK_DIV_1;
    REG(CLOCKS_CLK_USB_CTRL) = CLK_USB_AUXSRC_PLL_USB;
    REG(CLOCKS_CLK_USB_CTRL) = CLK_USB_AUXSRC_PLL_USB | CLK_ENABLE;
    rp2350_reset(RESET_USBCTRL);
    chipsharp_rp2_usb_start();
    armv7m_enable_irq(RP2350_IRQ_USBCTRL_IRQ);
    chipsharp_rp2_usb_connect();
}

void chipsharp_isr_irq14(void)
{
    chipsharp_rp2_usb_interrupt();
    armv7m_wake();
}

// ---- What the shared USB code asks of the chip -----------------------------------------------------------------------

// The masks, the console's waits and the time: the ARMv7-M base's, the time TIMER0's low word (rp2350_timer_low)
#define ARMV7M_USB_MICROSECONDS() rp2350_timer_low()
#include "armv7m_usb.h"

// EP_ABORT works on every RP2350 (RP2040-E2 was the RP2040 B0's and B1's)
int chipsharp_rp2_usb_can_abort(void)
{
    return 1;
}

typedef void *(*rom_table_lookup_fn)(u32 code, u32 mask);
typedef int (*rom_reboot_fn)(u32 flags, u32 delay_ms, u32 p0, u32 p1);

__attribute__((noreturn)) void chipsharp_usb_reboot(void)
{
    chipsharp_rp2_usb_disconnect();
    u32 since = rp2350_timer_low();
    while (rp2350_timer_low() - since < 2000u)
    {
    }

    rom_table_lookup_fn lookup = (rom_table_lookup_fn)(u32)*(volatile const u16 *)ROM_TABLE_LOOKUP;
    rom_reboot_fn reboot = (rom_reboot_fn)lookup(ROM_REBOOT, RT_FLAG_FUNC_ARM_SEC);
    reboot(REBOOT2_FLAG_REBOOT_TYPE_BOOTSEL | REBOOT2_FLAG_NO_RETURN_ON_SUCCESS, 10u, 0u, 0u);
    for (;;)
    {
    }
}

// ---- The console's functions of the hardware contract, the program's end -----------------------------------------------

// armv7m_usb_console.h's, on USBCTRL_IRQ (IRQ 14) and the shared driver; the HardFault's function rp2350_usb_fault, which
// rp2350_runtime.c's handler calls
#define ARMV7M_USB_IRQ RP2350_IRQ_USBCTRL_IRQ
#define ARMV7M_USB_POLL() chipsharp_rp2_usb_interrupt()
#define ARMV7M_USB_STARTED() chipsharp_rp2_usb_started()
#define ARMV7M_USB_BEFORE_HALT rp2350_usb_before_halt
#define ARMV7M_USB_FAULT rp2350_usb_fault
#include "armv7m_usb_console.h"
