// ChipSharp runtime for the ARMv7-M chips whose console is their own USB port (stm32f103_usb.c, stm32f411_usb.c,
// stm32h743_usb.c, nrf52840_usb.c, rp2350_usb.c): the console's functions of the hardware contract, on
// chipsharp_usb_cdc.c's console, and the program's end, the same on each chip but for its USB interrupt and its
// controller, which the chip's file names before it includes this file:
//
//   ARMV7M_USB_IRQ            the USB controller's interrupt (the NVIC's number)
//   ARMV7M_USB_POLL()         the controller's events handled, what its interrupt's handler does (the shared driver's
//                             chipsharp_dwc2_usb_interrupt or chipsharp_rp2_usb_interrupt, or the chip's own driver's)
//   ARMV7M_USB_STARTED()      true once the chip's start-up has started the USB port
//   ARMV7M_USB_BEFORE_HALT    the name of the program's end's function, which the chip's chipsharp_before_halt calls
//                             (stm32f103_usb_before_halt, ...)
// and, a chip that has them:
//   ARMV7M_USB_VBUS_IRQ       a second interrupt the poll answers, VBUS's (the nRF52840's POWER: USBDETECTED,
//                             USBREMOVED, USBPWRRDY)
//   ARMV7M_USB_QUIET_SYSTICK  SysTick's interrupt off at the program's end, SysTick counting on (the STM32F103's, the
//                             STM32F411's and the STM32H743's: below)
//   ARMV7M_USB_FAULT          the name of the HardFault's function when it is not the vector table's
//                             chipsharp_isr_hardfault (the RP2350's rp2350_usb_fault, which its runtime's handler calls
//                             for a fault that is not the stack's limit)
//   ARMV7M_USB_FAULT_PRIMASK  PRIMASK set before the outputs go off at a fault (the STM32F411's and the STM32H743's)
//
//   chipsharp_console_write,     Console.Write's bytes and the failures' messages (armv7m_console_failures.c), the
//   chipsharp_failure_write      latter sent before they return
//   ChipSharp_Runtime_ConsoleRead Console.Read: the next char the PC sent
//   ChipSharp_Runtime_ConsoleKeyAvailable  Console.KeyAvailable: whether one waits (chipsharp_usb_key_available)
//   ARMV7M_USB_BEFORE_HALT       from chipsharp_before_halt (the program ended, or failed): what the console holds goes
//                                out, then the chip answers the PC for ever, its other interrupts off, so that the PC can
//                                still open and close the port and touch it at 1200 baud (the program restarts, or the
//                                chip's bootloader starts: chipsharp_usb_reboot); it returns at once when the USB port
//                                never started (a failure before the start-up's end)
//   ARMV7M_USB_FAULT             a HardFault (a fault of the program's, or a failure's breakpoint without a debugger,
//                                ARMv7-M ARM B1.5.8): the outputs off, then the controller polled for ever (no interrupt
//                                preempts a HardFault), so that the PC can still open the port and touch it; the vector
//                                table's unhandled exception when the USB port never started. As chipsharp_isr_hardfault,
//                                a strong handler in place of the vector table's weak one, in a build with the USB console
//                                alone.
//
// Compiled in the chip's file's object, as armv7m_usb.h is (its reason): the chip's file includes it at its end, where
// these functions are in its order.

#ifndef ARMV7M_USB_CONSOLE_H
#define ARMV7M_USB_CONSOLE_H

#include "armv7m.h"

#ifndef ARMV7M_USB_FAULT
#define ARMV7M_USB_FAULT chipsharp_isr_hardfault
#endif

// chipsharp_usb_cdc.c's console
void chipsharp_usb_write(const char *bytes, u32 count);
void chipsharp_usb_flush(void);
int chipsharp_usb_read(void);
int chipsharp_usb_key_available(void);

#if __has_include("chipsharp_usb_class.h")
// A program with a USB keyboard, mouse or gamepad (only its build has chipsharp_usb_class.h): what it holds on the PC is
// let go when it ends, fails or faults (chipsharp_usb_class.c)
void chipsharp_usb_class_release(void);
#endif

// The ARMv7-M vector table's (armv7m_vectors.c): what an exception nobody handles does
void chipsharp_unhandled_exception(void);

// ---- The console's functions of the hardware contract ------------------------------------------------------------------

void chipsharp_console_write(const char *bytes, chipsharp_count count)
{
    chipsharp_usb_write(bytes, count);
}

// Nowhere in a program that owns the console's port (ChipSharp.Hardware.ConsolePort, the chip's UART file's:
// stm32f103_usart.c, stm32f411_usart.c, stm32h743_usart.c, nrf52840_uarte.c, rp2350_uart.c; its build has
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

chipsharp_i32 ChipSharp_Runtime_ConsoleKeyAvailable(void)
{
    return chipsharp_usb_key_available();
}

// ---- The program's end -------------------------------------------------------------------------------------------

// Answers the PC for ever: the controller polled, the core asleep (WFI) between its interrupts. PRIMASK is set, so the
// USB interrupt's handler never runs: the interrupt only wakes WFI (ARMv7-M ARM B1.5.19, and the ARMv8-M ARM for the
// RP2350's Cortex-M33: WFI wakes for an interrupt that would preempt but for PRIMASK), BASEPRI cleared so that it would;
// its pending bit is cleared before each look, so that one that comes after the look wakes the next WFI at once (the
// nRF52840's POWER interrupt, ARMV7M_USB_VBUS_IRQ, the same). With ARMV7M_USB_QUIET_SYSTICK, SysTick goes on counting
// (the USB code's time limits read it) without its interrupt, which would wake every WFI once pending (the nRF52840's
// and the RP2350's time is a timer of theirs). In a handler (a failure in an [Interrupt] method), whose priority the interrupt's does not exceed,
// it polls without sleeping.
__attribute__((noreturn)) static void answer_for_ever(void)
{
    u32 ipsr;
    __asm__ volatile("cpsid i\n\tmsr basepri, %0" : : "r"(0u) : "memory");
    __asm__ volatile("mrs %0, ipsr" : "=r"(ipsr));
    for (u32 word = 0; word < (CHIPSHARP_ARMV7M_VECTORS + 31u) / 32u; word++)
    {
        ARMV7M_NVIC_ICER[word] = 0xffffffffu;
    }

#ifdef ARMV7M_USB_QUIET_SYSTICK
    ARMV7M_SYST_CSR = ARMV7M_SYST_CSR_CLKSOURCE | ARMV7M_SYST_CSR_ENABLE;
    ARMV7M_ICSR = ARMV7M_ICSR_PENDSTCLR;
#endif
#ifdef ARMV7M_USB_VBUS_IRQ
    armv7m_enable_irq(ARMV7M_USB_VBUS_IRQ);
#endif
    armv7m_enable_irq(ARMV7M_USB_IRQ);
    for (;;)
    {
#ifdef ARMV7M_USB_VBUS_IRQ
        ARMV7M_NVIC_ICPR[ARMV7M_USB_VBUS_IRQ / 32u] = 1u << (ARMV7M_USB_VBUS_IRQ % 32u);
#endif
        ARMV7M_NVIC_ICPR[ARMV7M_USB_IRQ / 32u] = 1u << (ARMV7M_USB_IRQ % 32u);
        ARMV7M_USB_POLL();
        if ((ipsr & 0x1ffu) == 0)
        {
            __asm__ volatile("dsb\n\twfi" : : : "memory");
        }
    }
}

// The program ended or failed (chipsharp_before_halt): what the console holds goes out, then the chip answers the PC for
// ever. Returns at once when the USB port never started.
void ARMV7M_USB_BEFORE_HALT(void)
{
    if (!ARMV7M_USB_STARTED())
    {
        return;
    }

#if __has_include("chipsharp_usb_class.h")
    chipsharp_usb_class_release();
#endif
    chipsharp_usb_flush();
    answer_for_ever();
}

#if __has_include("chipsharp_outputs_off.h")
// A program that drives PWM outputs, or the STM32H743's DAC outputs (only its build has chipsharp_outputs_off.h): a fault
// stops it for good, so they go off first (the chip's: stm32f103_pwm.c, stm32f411_pwm.c, stm32h743_adc.c, nrf52840_pwm.c,
// rp2350_pwm.c)
void chipsharp_outputs_off(void);
#endif

// A HardFault: the outputs off, then the controller polled for ever, so that the PC can still open and close the port and
// touch it.
void ARMV7M_USB_FAULT(void)
{
#if __has_include("chipsharp_outputs_off.h")
#ifdef ARMV7M_USB_FAULT_PRIMASK
    __asm__ volatile("cpsid i" ::: "memory");
#endif
    chipsharp_outputs_off();
#endif
    if (!ARMV7M_USB_STARTED())
    {
        chipsharp_unhandled_exception();
    }

#if __has_include("chipsharp_usb_class.h")
    chipsharp_usb_class_release();
#endif
    for (;;)
    {
        ARMV7M_USB_POLL();
    }
}

#endif
