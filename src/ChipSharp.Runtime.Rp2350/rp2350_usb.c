// ChipSharp runtime for the Raspberry Pi RP2350 (its Arm cores): the console on the chip's own USB port, for a board
// whose "consolePort" is "usb" (the board "rp2350-zero-usb": the RP2350-Zero's USB-C port is wired to the chip's USB, and
// the board has no USB-serial chip). Rp2350Runtime builds this file in then, and only then. Not yet tried on a real
// board.
//
// rp2040_usb.c at the RP2350's addresses, on the ARMv7-M base: the USB device is chipsharp_usb_cdc.c's CDC ACM function
// on chipsharp_rp2_usb.c's USB controller (USBCTRL, the RP2040's block at the same addresses: RP2350 datasheet 12.7,
// chips/svd/RP2350.svd); this file is what is the RP2350's:
//
//   rp2350_usb_start             from chipsharp_chip_init: PLL_USB at 48 MHz (rp2350_usb_pll_start), clk_usb from it,
//                                USBCTRL through a reset (RESETS bit 28), the controller set up (chipsharp_rp2_usb_start:
//                                its write of MAIN_CTRL also clears PHY_ISO, which isolates the PHY from reset on the
//                                RP2350, as TinyUSB's dcd_init's does), USBCTRL_IRQ (IRQ 14) on, the pull-up on D+
//   rp2350_usb_pll_start         PLL_USB at 12 MHz * 100 = 1200 MHz / 5 / 5 = 48 MHz (pico-sdk 2.2.0's, the RP2040's),
//                                once: rp2350_adc.c's clk_adc runs from it too
//   chipsharp_isr_irq14          USBCTRL_IRQ (datasheet 3.2, Table 95), which also wakes the console's waits
//   chipsharp_console_write,     Console.Write's bytes and the failures' messages (armv7m_console_failures.c), the
//   chipsharp_failure_write      latter sent before they return
//   ChipSharp_Runtime_ConsoleRead Console.Read: the next char the PC sent
//   rp2350_usb_before_halt       from chipsharp_before_halt (the program ended, or failed): what the console holds goes
//                                out, then the chip answers the PC for ever, its other interrupts off, so that the PC can
//                                still open the port at 1200 baud to reboot it into BOOTSEL
//   rp2350_usb_fault             from the HardFault handler (rp2350_runtime.c) for a fault that is not the stack's: the
//                                same, polling the controller (no interrupt preempts a HardFault)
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

// chipsharp_rp2_usb.c, chipsharp_usb_cdc.c
void chipsharp_rp2_usb_start(void);
void chipsharp_rp2_usb_connect(void);
void chipsharp_rp2_usb_disconnect(void);
void chipsharp_rp2_usb_interrupt(void);
int chipsharp_rp2_usb_started(void);
void chipsharp_usb_write(const char *bytes, u32 count);
void chipsharp_usb_flush(void);
int chipsharp_usb_read(void);
void chipsharp_unhandled_exception(void);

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

// The runtime's interrupts masked (BASEPRI, the ARMv7-M base's), and back as they were.
u32 chipsharp_usb_mask(void)
{
    return armv7m_mask();
}

void chipsharp_usb_unmask(u32 state)
{
    armv7m_unmask(state);
}

// A wait of the console's: asleep until an interrupt comes (armv7m_sleep, which USBCTRL_IRQ's handler ends), or at once
// when none can come (masked, or in a handler: armv7m_masked).
void chipsharp_usb_wait_prepare(void)
{
    armv7m_woken = 0;
}

void chipsharp_usb_wait(void)
{
    if (!armv7m_masked())
    {
        armv7m_sleep(&armv7m_woken);
    }
}

u32 chipsharp_usb_microseconds(void)
{
    return rp2350_timer_low();
}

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

// ---- The console's functions of the hardware contract ------------------------------------------------------------------

void chipsharp_console_write(const char *bytes, chipsharp_count count)
{
    chipsharp_usb_write(bytes, count);
}

// Nowhere in a program that owns the console's port (ChipSharp.Hardware.ConsolePort, rp2350_uart.c: its build has
// chipsharp_console_port.h).
void chipsharp_failure_write(const char *text, chipsharp_count count)
{
#if __has_include("chipsharp_console_port.h")
    (void)text;
    (void)count;
#else
    chipsharp_usb_write(text, count);
    chipsharp_usb_flush();
#endif
}

chipsharp_i32 ChipSharp_Runtime_ConsoleRead(void)
{
    return chipsharp_usb_read();
}

// ---- The program's end -------------------------------------------------------------------------------------------

// Answers the PC for ever: the controller polled, the core asleep (WFI) between its interrupts. PRIMASK is set, so
// USBCTRL_IRQ's handler never runs: the interrupt only wakes WFI (ARMv8-M ARM: WFI wakes for an interrupt that would
// preempt but for PRIMASK), BASEPRI cleared so that it would; its pending bit is cleared before each look, so that one
// that comes after the look wakes the next WFI at once. In a handler (a failure in an [Interrupt] method), whose
// priority the interrupt's does not exceed, it polls without sleeping.
__attribute__((noreturn)) static void answer_for_ever(void)
{
    u32 ipsr;
    __asm__ volatile("cpsid i\n\tmsr basepri, %0" : : "r"(0u) : "memory");
    __asm__ volatile("mrs %0, ipsr" : "=r"(ipsr));
    for (u32 word = 0; word < (CHIPSHARP_ARMV7M_VECTORS + 31u) / 32u; word++)
    {
        ARMV7M_NVIC_ICER[word] = 0xffffffffu;
    }

    armv7m_enable_irq(RP2350_IRQ_USBCTRL_IRQ);
    for (;;)
    {
        ARMV7M_NVIC_ICPR[RP2350_IRQ_USBCTRL_IRQ / 32u] = 1u << (RP2350_IRQ_USBCTRL_IRQ % 32u);
        chipsharp_rp2_usb_interrupt();
        if ((ipsr & 0x1ffu) == 0)
        {
            __asm__ volatile("dsb\n\twfi" : : : "memory");
        }
    }
}

// The program ended or failed (chipsharp_before_halt): what the console holds goes out, then the chip answers the PC for
// ever. Returns at once when the USB port never started.
void rp2350_usb_before_halt(void)
{
    if (!chipsharp_rp2_usb_started())
    {
        return;
    }

    chipsharp_usb_flush();
    answer_for_ever();
}

#if __has_include("chipsharp_outputs_off.h")
// A program that drives PWM outputs (only its build has chipsharp_outputs_off.h): a fault stops it for good, so they go
// low first (rp2350_pwm.c)
void chipsharp_outputs_off(void);
#endif

// A HardFault that is not the stack's limit (rp2350_runtime.c's handler branches here): the controller polled for ever.
void rp2350_usb_fault(void)
{
#if __has_include("chipsharp_outputs_off.h")
    chipsharp_outputs_off();
#endif
    if (!chipsharp_rp2_usb_started())
    {
        chipsharp_unhandled_exception();
    }

    for (;;)
    {
        chipsharp_rp2_usb_interrupt();
    }
}
