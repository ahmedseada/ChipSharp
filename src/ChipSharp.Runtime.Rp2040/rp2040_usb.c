// ChipSharp runtime for the Raspberry Pi RP2040: the console on the chip's own USB port, for a board whose
// "consolePort" is "usb" (the board "pico-usb"; Rp2040Runtime builds this file in then, and only then). Not yet tried on
// a real board.
//
// The USB device is chipsharp_usb_cdc.c's CDC ACM function (the requests, the line state, the 1200-baud touch, the
// console's buffers) on chipsharp_rp2_usb.c's USB controller (USBCTRL, the RP2350's too); this file is what is the
// RP2040's: the clocks and the reset of the block, its interrupt, the time, the reboot into BOOTSEL, and the console's
// functions of the hardware contract.
//
//   rp2040_usb_start             from chipsharp_chip_init: PLL_USB at 48 MHz (rp2040_usb_pll_start), clk_usb from it,
//                                USBCTRL out of reset, the controller set up (chipsharp_rp2_usb_start), USBCTRL_IRQ (IRQ
//                                5) on, the pull-up on D+: the PC sees the device from start-up on, whatever the program
//                                does, so that it can always reboot the chip into BOOTSEL to flash it
//   rp2040_usb_pll_start         PLL_USB at 12 MHz * 100 = 1200 MHz / 5 / 5 = 48 MHz, pico-sdk 2.2.0's (hardware_clocks'
//                                PLL_USB_VCO_FREQ_HZ, POSTDIV1, POSTDIV2), once: rp2040_adc.c's clk_adc runs from it too
//   chipsharp_isr_irq5           USBCTRL_IRQ (datasheet 2.3.2, Table 80)
//   chipsharp_console_write      Console.Write's bytes: the USB console's send buffer (dropped until the PC opens the port)
//   chipsharp_uart0_write,       the failures' messages (rp2040_failures.c, rp2040_i2c.c, rp2040_spi.c, armv6m_failures.c):
//   chipsharp_failure_write      the same, and sent before they return, so that they are out before the chip stops
//   ChipSharp_Runtime_ConsoleRead Console.Read: the next char the PC sent
//   chipsharp_before_halt        the failure stop's (armv6m_failures.c): what the console holds goes out first
//   chipsharp_isr_hardfault      a failure's breakpoint without a debugger is a HardFault (ARMv6-M ARM B1.5.6): its
//                                handler keeps answering the PC (polling the controller: no interrupt preempts a
//                                HardFault), so that it can still open the port at 1200 baud to reboot the chip into
//                                BOOTSEL; a program that ends sleeps with its interrupts on (armv6m_startup.c), the USB
//                                interrupt's among them, and answers it the same way
//
// The reboot into BOOTSEL (the 1200-baud touch): the pull-up off, so that the PC sees the device go (as Arduino-Pico's
// SerialUSB.cpp does before it), 2 ms, then the boot ROM's _reset_to_usb_boot(0, 0) (datasheet 2.8.3, the boot ROM's
// functions: code 'UB', pico-sdk 2.2.0's ROM_FUNC_RESET_USB_BOOT in boot/bootrom_constants.h, which pico-sdk's
// rom_reset_usb_boot calls), found as pico-sdk's rom_func_lookup finds it: rom_table_lookup (its 16-bit pointer at 0x18)
// in the function table (0x14). Its arguments: no activity LED (gpio_activity_pin_mask 0), both of BOOTSEL's interfaces
// (disable_interface_mask 0: the drive RPI-RP2 and PICOBOOT). The chip restarts through the watchdog as that drive,
// which chipsharp flash copies the .uf2 to.
//
// A firmware with the live loader (chipsharp build --live-loader, whose files include chipsharp_live.h) talks over UART0,
// and so does its console, exactly as on the Pico: the USB port is not started, and the console's functions are
// UART0's (rp2040_runtime.c's and rp2040_uart.c's, under other names on a board with the USB console).

#include "chipsharp_hardware.h"

#if __has_include("chipsharp_live.h")
#define LIVE 1
#else
#define LIVE 0
#endif

typedef unsigned int u32;

#define REG(address) (*(volatile u32 *)(address))
#define ALIAS_SET 0x2000u
#define ALIAS_CLEAR 0x3000u

#define RESETS_RESET 0x4000c000u
#define RESETS_RESET_DONE 0x4000c008u
#define RESET_PLL_USB (1u << 13)
#define RESET_USBCTRL (1u << 24)

#define CLK_USB_CTRL 0x40008054u
#define CLK_USB_DIV 0x40008058u
#define CLK_USB_AUXSRC_PLL_USB (0u << 5)
#define CLK_ENABLE (1u << 11)
#define CLK_DIV_1 (1u << 8) // INT, bits 9-8

#define PLL_USB_CS 0x4002c000u
#define PLL_USB_PWR 0x4002c004u
#define PLL_USB_FBDIV_INT 0x4002c008u
#define PLL_USB_PRIM 0x4002c00cu
#define PLL_LOCK (1u << 31)
#define PLL_PWR_PD (1u << 0)
#define PLL_PWR_POSTDIVPD (1u << 3)
#define PLL_PWR_VCOPD (1u << 5)

#define TIMER_TIMERAWL 0x40054028u
#define SYSINFO_CHIP_ID 0x40000000u
#define NVIC_ISER 0xe000e100u
#define USBCTRL_IRQ 5u

// The boot ROM's table pointers (datasheet 2.8.3; pico-sdk's bootrom_constants.h: BOOTROM_FUNC_TABLE_OFFSET 0x14,
// BOOTROM_TABLE_LOOKUP_OFFSET 0x18) and reset_usb_boot's code, ROM_TABLE_CODE('U', 'B')
#define ROM_FUNC_TABLE 0x14u
#define ROM_TABLE_LOOKUP 0x18u
#define ROM_RESET_USB_BOOT ('U' | ('B' << 8))

// chipsharp_rp2_usb.c, chipsharp_usb_cdc.c
void chipsharp_rp2_usb_start(void);
void chipsharp_rp2_usb_connect(void);
void chipsharp_rp2_usb_disconnect(void);
void chipsharp_rp2_usb_interrupt(void);
int chipsharp_rp2_usb_started(void);
void chipsharp_usb_write(const char *bytes, u32 count);
void chipsharp_usb_flush(void);
int chipsharp_usb_read(void);
int chipsharp_usb_key_available(void);

// UART0's console (rp2040_runtime.c, rp2040_uart.c), the live loader's firmware's
void rp2040_uart0_console_write(const char *bytes, unsigned int count);
int rp2040_uart0_console_read(void);
int rp2040_uart0_console_key_available(void);

static void unreset(u32 blocks)
{
    REG(RESETS_RESET + ALIAS_SET) = blocks;
    REG(RESETS_RESET + ALIAS_CLEAR) = blocks;
    while ((REG(RESETS_RESET_DONE) & blocks) != blocks)
    {
    }
}

// ---- Start-up ------------------------------------------------------------------------------------------------------

static u32 pll_usb_started;

// PLL_USB at 48 MHz (pico-sdk's pll_init: REFDIV and FBDIV before the VCO is powered, the lock, then the post dividers),
// once; the USB console's and the analog inputs' clock (rp2040_adc.c, which calls this on a board with the USB console).
void rp2040_usb_pll_start(void)
{
    if (pll_usb_started)
    {
        return;
    }

    unreset(RESET_PLL_USB);
    REG(PLL_USB_CS) = 1u;           // REFDIV
    REG(PLL_USB_FBDIV_INT) = 100u;  // 12 MHz * 100 = 1200 MHz (the VCO's range is 750 to 1600 MHz: pico-sdk's
                                    // PICO_PLL_VCO_MIN_FREQ_HZ and _MAX_)
    REG(PLL_USB_PWR + ALIAS_CLEAR) = PLL_PWR_PD | PLL_PWR_VCOPD;
    while ((REG(PLL_USB_CS) & PLL_LOCK) == 0)
    {
    }

    REG(PLL_USB_PRIM) = (5u << 16) | (5u << 12); // POSTDIV1, POSTDIV2: 1200 MHz / 25 = 48 MHz
    REG(PLL_USB_PWR + ALIAS_CLEAR) = PLL_PWR_POSTDIVPD;
    pll_usb_started = 1;
}

void rp2040_usb_start(void)
{
    if (LIVE)
    {
        return;
    }

    rp2040_usb_pll_start();
    // clk_usb: PLL_USB, undivided (pico-sdk's clock_configure_undivided: stopped while its source changes, as clk_usb has
    // no glitchless mux)
    REG(CLK_USB_CTRL) = 0;
    REG(CLK_USB_DIV) = CLK_DIV_1;
    REG(CLK_USB_CTRL) = CLK_USB_AUXSRC_PLL_USB;
    REG(CLK_USB_CTRL) = CLK_USB_AUXSRC_PLL_USB | CLK_ENABLE;
    unreset(RESET_USBCTRL);
    chipsharp_rp2_usb_start();
    REG(NVIC_ISER) = 1u << USBCTRL_IRQ;
    chipsharp_rp2_usb_connect();
}

void chipsharp_isr_irq5(void)
{
    chipsharp_rp2_usb_interrupt();
}

// ---- What the shared USB code asks of the chip -----------------------------------------------------------------------

// The runtime's interrupts masked (PRIMASK, as the RP2040's runtime masks them), and back as they were.
u32 chipsharp_usb_mask(void)
{
    u32 primask;
    __asm__ volatile("mrs %0, primask\n\tcpsid i" : "=r"(primask)::"memory");
    return primask;
}

void chipsharp_usb_unmask(u32 primask)
{
    __asm__ volatile("msr primask, %0" ::"r"(primask) : "memory");
}

void chipsharp_usb_wait_prepare(void)
{
}

// A wait of the console's: asleep (WFE) until an interrupt comes, whose return sets the event register, so one that
// came after the look wakes it at once (rp2040_uart.c's Console.Read waits so); polling (returning at once) when no
// interrupt can come: masked, or in a handler (all of the runtime's have one priority).
void chipsharp_usb_wait(void)
{
    u32 primask;
    u32 ipsr;
    __asm__ volatile("mrs %0, primask" : "=r"(primask));
    __asm__ volatile("mrs %0, ipsr" : "=r"(ipsr));
    if ((primask & 1u) == 0 && (ipsr & 0x3fu) == 0)
    {
        __asm__ volatile("wfe");
    }
}

u32 chipsharp_usb_microseconds(void)
{
    return REG(TIMER_TIMERAWL);
}

// EP_ABORT works from the B2 on (TinyUSB's dcd_rp2040.c, reset_ep0: "Due to Errata RP2040-E2: ABORT flag is only
// applicable for B2 and later (unusable for B0, B1)"; it checks rp2040_chip_version() >= 2: CHIP_ID's REVISION, bits
// 31-28)
int chipsharp_rp2_usb_can_abort(void)
{
    return (REG(SYSINFO_CHIP_ID) >> 28) >= 2u;
}

typedef void *(*rom_table_lookup_fn)(const unsigned short *table, u32 code);
typedef void (*rom_reset_usb_boot_fn)(u32 gpio_activity_pin_mask, u32 disable_interface_mask);

__attribute__((noreturn)) void chipsharp_usb_reboot(void)
{
    chipsharp_rp2_usb_disconnect();
    u32 since = REG(TIMER_TIMERAWL);
    while (REG(TIMER_TIMERAWL) - since < 2000u)
    {
    }

    rom_table_lookup_fn lookup = (rom_table_lookup_fn)(u32)*(volatile const unsigned short *)ROM_TABLE_LOOKUP;
    const unsigned short *table = (const unsigned short *)(u32)*(volatile const unsigned short *)ROM_FUNC_TABLE;
    rom_reset_usb_boot_fn reset_usb_boot = (rom_reset_usb_boot_fn)lookup(table, ROM_RESET_USB_BOOT);
    reset_usb_boot(0, 0);
    for (;;)
    {
    }
}

// ---- The console's functions of the hardware contract ------------------------------------------------------------------

void chipsharp_console_write(const char *bytes, chipsharp_count count)
{
    if (LIVE)
    {
        rp2040_uart0_console_write(bytes, count);
    }
    else
    {
        chipsharp_usb_write(bytes, count);
    }
}

// The failures' messages; nowhere in a program that owns the console's port (ChipSharp.Hardware.ConsolePort,
// rp2040_uart.c: its build has chipsharp_console_port.h).
static void failure_write(const char *bytes, unsigned int count)
{
#if __has_include("chipsharp_console_port.h")
    (void)bytes;
    (void)count;
#else
    if (LIVE)
    {
        rp2040_uart0_console_write(bytes, count);
    }
    else
    {
        chipsharp_usb_write(bytes, count);
        chipsharp_usb_flush();
    }
#endif
}

void chipsharp_uart0_write(const char *bytes, unsigned int count)
{
    failure_write(bytes, count);
}

void chipsharp_failure_write(const char *text, chipsharp_count count)
{
    failure_write(text, count);
}

chipsharp_i32 ChipSharp_Runtime_ConsoleRead(void)
{
    return LIVE ? rp2040_uart0_console_read() : chipsharp_usb_read();
}

chipsharp_i32 ChipSharp_Runtime_ConsoleKeyAvailable(void)
{
    return LIVE ? rp2040_uart0_console_key_available() : chipsharp_usb_key_available();
}
#if __has_include("chipsharp_usb_class.h")
// A program with a keyboard, a mouse or a gamepad (only its build has chipsharp_usb_class.h): whatever it held on the PC
// is let go when it fails or faults (and when it ends: armv6m_startup.c)
void chipsharp_usb_class_release(void);
#endif

void chipsharp_before_halt(void)
{
#if __has_include("chipsharp_usb_class.h")
    chipsharp_usb_class_release();
#endif
    if (!LIVE)
    {
        chipsharp_usb_flush();
    }
}

#if __has_include("chipsharp_outputs_off.h")
// A program that drives PWM outputs (only its build has chipsharp_outputs_off.h): a fault stops it for good, so they go
// low first (rp2040_pwm.c), as the failures' breakpoint has done already
void chipsharp_outputs_off(void);
#endif

void chipsharp_isr_hardfault(void)
{
#if __has_include("chipsharp_outputs_off.h")
    chipsharp_outputs_off();
#endif
    if (!chipsharp_rp2_usb_started())
    {
        for (;;)
        {
            __asm__ volatile("wfi"); // as the ARMv6-M runtime's unhandled exception
        }
    }

#if __has_include("chipsharp_usb_class.h")
    chipsharp_usb_class_release();
#endif
    for (;;)
    {
        chipsharp_rp2_usb_interrupt();
    }
}
