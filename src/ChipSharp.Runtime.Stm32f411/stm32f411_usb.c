// ChipSharp runtime for the STM32F411CE: the console on the chip's own USB port, for a board whose "consolePort" is
// "usb" (the board "blackpill-f411-usb": the Black Pill's USB-C port is wired to the chip's OTG_FS, PA11 D- and PA12 D+,
// and the board has no USB-serial chip). Stm32f411Runtime builds this file in then, and only then. Not yet tried on a
// real board.
//
// The USB device is chipsharp_usb_cdc.c's CDC ACM function on chipsharp_dwc2_usb.c's driver of the chip's OTG_FS
// (Synopsys' DWC2 core: RM0383 Rev 4 chapter 22); this file is what is the STM32F411's, rp2350_usb.c's part on the
// ARMv7-M base:
//
//   stm32f411_usb_start          from chipsharp_chip_init: OTG_FS's clock (RCC_AHB2ENR.OTGFSEN; its 48 MHz is the
//                                PLL's Q output, which the start-up sets already: PLLQ 4, RM0383 6.3.2), PA11 and PA12
//                                its pins (AF10, DS10314 Table 9), the core through its reset, the PHY on with VBUS
//                                sensing off (GCCFG: below), the core as a device (chipsharp_dwc2_usb_start), OTG_FS's
//                                interrupt (IRQ 67, RM0383 Table 37) on, the pull-up on D+
//   chipsharp_isr_irq67          OTG_FS's interrupt, which also wakes the console's waits
//   chipsharp_console_write,     Console.Write's bytes and the failures' messages (armv7m_console_failures.c), the
//   chipsharp_failure_write      latter sent before they return
//   ChipSharp_Runtime_ConsoleRead Console.Read: the next char the PC sent
//   stm32f411_usb_before_halt    from chipsharp_before_halt (the program ended, or failed): what the console holds goes
//                                out, then the chip answers the PC for ever, its other interrupts off
//   chipsharp_isr_hardfault      a fault: the outputs off (a program with PWM), then the core polled for ever (no
//                                interrupt preempts a HardFault)
//
// VBUS: the Black Pill wires VBUS to no pin of the chip's (PA9, OTG_FS_VBUS, is USART1's TX here), so the core's VBUS
// sensing is off and VBUS taken as there (GCCFG's NOVBUSSENS, with VBUSASEN and VBUSBSEN 0: RM0383 22.5, "The VBUS pin
// can be freed by disabling the VBUS sensing option ... the VBUS is considered internally to be always at VBUS valid
// level (5 V)"; 22.16.2, OTG_FS_GCCFG; not in ST's SVD), the transceiver powered (PWRDWN 1). The board has no pull-up
// of its own on PA12 (WeAct's MiniF4x1Cx_V31 schematic: PA11 and PA12 straight to the USB-C port, whose CC lines have
// R7 and R8, 5.1 kOhm to GND): the core's own 1.5 kOhm pull-up is D+'s.
//
// The 1200-baud touch restarts the program (chipsharp_usb_reboot): the device off the bus (DCTL's SDIS), 10 ms, so that
// the PC sees it go, then a system reset (SCB_AIRCR's SYSRESETREQ, ARMv7-M ARM B3.2.6). The Black Pill is flashed through
// the ST-LINK, which needs no touch; ST's ROM USB DFU (BOOT0) would need dfu-util and a driver: not this.

#include "stm32f411_chip.h"

// OTG_FS (RM0383 22.2, 22.16.1): the core's registers at 0x50000000 (ST's SVD: OTG_FS_GLOBAL), 1.25 KB of FIFO RAM
#define USB_BASE OTG_FS_GLOBAL_FS_GOTGCTL_ADDRESS
#define USB_FIFO_BYTES 1280u

// PA11 and PA12's alternate function OTG_FS_DM and OTG_FS_DP (DS10314 Table 9)
#define AF_OTG_FS 10u

// GCCFG's NOVBUSSENS (RM0383 22.16.2; ST's SVD has bits 16-20 of the register only)
#define GCCFG_NOVBUSSENS (1u << 21)

// chipsharp_dwc2_usb_start's options: the turnaround time for an AHB clock of 32 MHz and more, 6 (RM0383 Table 132:
// HCLK is 96 MHz); no ES0392 workaround (the STM32H743's)
#define DWC2_TRDT(value) ((value) << 10)
#define USB_TRDT 6u

// The Application Interrupt and Reset Control register (ARMv7-M ARM B3.2.6): VECTKEY 0x05FA, SYSRESETREQ (bit 2)
#define SCB_AIRCR (*(volatile u32 *)0xe000ed0cu)
#define AIRCR_SYSRESETREQ 0x05fa0004u
#define DISCONNECT_US 10000u

// chipsharp_dwc2_usb.c, chipsharp_usb_cdc.c
void chipsharp_dwc2_usb_reset(u32 base);
void chipsharp_dwc2_usb_start(u32 base, u32 fifo_bytes, u32 options);
void chipsharp_dwc2_usb_connect(void);
void chipsharp_dwc2_usb_disconnect(void);
void chipsharp_dwc2_usb_interrupt(void);
int chipsharp_dwc2_usb_started(void);
void chipsharp_usb_write(const char *bytes, u32 count);
void chipsharp_usb_flush(void);
int chipsharp_usb_read(void);
void chipsharp_unhandled_exception(void);

// ---- Start-up ------------------------------------------------------------------------------------------------------

void stm32f411_usb_start(void)
{
    stm32_clock_on(&RCC_AHB2ENR, RCC_AHB2ENR_OTGFSEN_MASK);
    stm32_alternate(STM32F411CE_PIN_PA11, AF_OTG_FS, 0, STM32_SPEED_HIGH);
    stm32_alternate(STM32F411CE_PIN_PA12, AF_OTG_FS, 0, STM32_SPEED_HIGH);
    chipsharp_dwc2_usb_reset(USB_BASE);
    OTG_FS_GLOBAL_FS_GCCFG = OTG_FS_GLOBAL_FS_GCCFG_PWRDWN_MASK | GCCFG_NOVBUSSENS;
    chipsharp_dwc2_usb_start(USB_BASE, USB_FIFO_BYTES, DWC2_TRDT(USB_TRDT));
    armv7m_enable_irq(STM32F411CE_IRQ_OTG_FS);
    chipsharp_dwc2_usb_connect();
}

void chipsharp_isr_irq67(void)
{
    chipsharp_dwc2_usb_interrupt();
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

// A wait of the console's: asleep until an interrupt comes (armv7m_sleep, which OTG_FS's handler ends), or at once when
// none can come (masked, or in a handler: armv7m_masked).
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
    return (u32)armv7m_microseconds();
}

// The 1200-baud touch: the program starts again (the PC sees the device go and come back).
__attribute__((noreturn)) void chipsharp_usb_reboot(void)
{
    chipsharp_dwc2_usb_disconnect();
    u32 since = chipsharp_usb_microseconds();
    while (chipsharp_usb_microseconds() - since < DISCONNECT_US)
    {
    }

    __asm__ volatile("dsb" ::: "memory");
    SCB_AIRCR = AIRCR_SYSRESETREQ;
    __asm__ volatile("dsb" ::: "memory");
    for (;;)
    {
    }
}

// ---- The console's functions of the hardware contract ------------------------------------------------------------------

void chipsharp_console_write(const char *bytes, chipsharp_count count)
{
    chipsharp_usb_write(bytes, count);
}

// Nowhere in a program that owns the console's port (ChipSharp.Hardware.ConsolePort, stm32f411_usart.c: its build has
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

// Answers the PC for ever: the core polled, the CPU asleep (WFI) between its interrupts. PRIMASK is set, so OTG_FS's
// handler never runs: the interrupt only wakes WFI (ARMv7-M ARM B1.5.19: WFI wakes for an interrupt that would preempt
// but for PRIMASK), BASEPRI cleared so that it would; its pending bit is cleared before each look, so that one that comes
// after the look wakes the next WFI at once. SysTick goes on counting (the USB code's time limits read it) without its
// interrupt, which would wake every WFI once pending. In a handler (a failure in an [Interrupt] method), whose priority
// the interrupt's does not exceed, it polls without sleeping.
__attribute__((noreturn)) static void answer_for_ever(void)
{
    u32 ipsr;
    __asm__ volatile("cpsid i\n\tmsr basepri, %0" : : "r"(0u) : "memory");
    __asm__ volatile("mrs %0, ipsr" : "=r"(ipsr));
    for (u32 word = 0; word < (CHIPSHARP_ARMV7M_VECTORS + 31u) / 32u; word++)
    {
        ARMV7M_NVIC_ICER[word] = 0xffffffffu;
    }

    ARMV7M_SYST_CSR = ARMV7M_SYST_CSR_CLKSOURCE | ARMV7M_SYST_CSR_ENABLE;
    ARMV7M_ICSR = ARMV7M_ICSR_PENDSTCLR;
    armv7m_enable_irq(STM32F411CE_IRQ_OTG_FS);
    for (;;)
    {
        ARMV7M_NVIC_ICPR[STM32F411CE_IRQ_OTG_FS / 32u] = 1u << (STM32F411CE_IRQ_OTG_FS % 32u);
        chipsharp_dwc2_usb_interrupt();
        if ((ipsr & 0x1ffu) == 0)
        {
            __asm__ volatile("dsb\n\twfi" : : : "memory");
        }
    }
}

// The program ended or failed (chipsharp_before_halt): what the console holds goes out, then the chip answers the PC for
// ever. Returns at once when the USB port never started.
void stm32f411_usb_before_halt(void)
{
    if (!chipsharp_dwc2_usb_started())
    {
        return;
    }

    chipsharp_usb_flush();
    answer_for_ever();
}

#if __has_include("chipsharp_outputs_off.h")
// A program that drives PWM outputs (only its build has chipsharp_outputs_off.h): a fault stops it for good, so they go
// low first (stm32f411_pwm.c)
void chipsharp_outputs_off(void);
#endif

// A HardFault (the base's vector table names this handler, weak elsewhere): the core polled for ever, so that the PC can
// still open and close the port.
void chipsharp_isr_hardfault(void)
{
#if __has_include("chipsharp_outputs_off.h")
    __asm__ volatile("cpsid i" ::: "memory");
    chipsharp_outputs_off();
#endif
    if (!chipsharp_dwc2_usb_started())
    {
        chipsharp_unhandled_exception();
    }

    for (;;)
    {
        chipsharp_dwc2_usb_interrupt();
    }
}
