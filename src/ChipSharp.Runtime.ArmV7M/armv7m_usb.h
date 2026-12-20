// ChipSharp runtime for the ARMv7-M chips whose console is their own USB port (stm32f103_usb.c, stm32f411_usb.c,
// stm32h743_usb.c, nrf52840_usb.c, rp2350_usb.c): what chipsharp_usb_cdc.c asks of the chip that is the ARMv7-M base's
// and the same on each, and the system reset that ends the 1200-baud touch of the chips whose touch restarts them.
//
//   chipsharp_usb_mask,          the runtime's interrupts masked (BASEPRI, the base's armv7m_mask), and back as they
//   chipsharp_usb_unmask         were
//   chipsharp_usb_wait_prepare,  a wait of the console's: asleep until an interrupt comes (armv7m_sleep, which the USB
//   chipsharp_usb_wait           interrupt's handler ends: armv7m_wake), or at once when none can come (masked, or in a
//                                handler: armv7m_masked)
//   chipsharp_usb_microseconds   the microseconds since start-up, the low 32 bits: the base's armv7m_microseconds
//                                (SysTick's, armv7m_systick.c; the nRF52840's TIMER1, nrf52840_runtime.c), or the chip's
//                                ARMV7M_USB_MICROSECONDS() when it defines one before it includes this file (the RP2350's
//                                TIMER0, rp2350_timer_low)
//   armv7m_usb_system_reset      a system reset (SCB's AIRCR, SYSRESETREQ: ARMv7-M ARM B3.2.6; PM0056 Rev 7 4.4.5): the
//                                end of the chip's chipsharp_usb_reboot when the touch restarts it (the STM32F103's,
//                                F411's and H743's program; the nRF52840's bootloader, which GPREGRET tells to start its
//                                UF2 drive), every write before it done first (DSB)
//
// Compiled in the chip's file's object, not one of its own: the chip's file includes it where these functions are in its
// order (after its start-up and its USB interrupt's handler, before its own chipsharp_usb_reboot), so that each program is
// what it was, to the byte (an object more would move every function after it; espressif_pulse_counter.h is compiled the
// same way). armv7m_usb_console.h has the rest the chips share: the console's functions of the hardware contract and the
// program's end.

#ifndef ARMV7M_USB_H
#define ARMV7M_USB_H

#include "armv7m.h"

// The Application Interrupt and Reset Control register (ARMv7-M ARM B3.2.6): VECTKEY 0x05FA in bits 31-16, SYSRESETREQ
// bit 2
#define ARMV7M_AIRCR_ADDRESS 0xe000ed0cu
#define ARMV7M_AIRCR_SYSRESETREQ 0x05fa0004u

#ifndef ARMV7M_USB_MICROSECONDS
#define ARMV7M_USB_MICROSECONDS() ((u32)armv7m_microseconds())
#endif

// The runtime's interrupts masked (BASEPRI, the ARMv7-M base's), and back as they were.
u32 chipsharp_usb_mask(void)
{
    return armv7m_mask();
}

void chipsharp_usb_unmask(u32 state)
{
    armv7m_unmask(state);
}

// A wait of the console's: asleep until an interrupt comes (armv7m_sleep, which the USB interrupt's handler ends), or at
// once when none can come (masked, or in a handler: armv7m_masked).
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
    return ARMV7M_USB_MICROSECONDS();
}

// The system reset: the writes before it done (DSB), SYSRESETREQ with its key, and nothing after it but the wait for the
// reset (DSB, then a loop). Always inlined, before the compiler weighs the other calls of the chip's chipsharp_usb_reboot:
// as a call to a function that never returns, it would make the code before it look rarely run, and the calls the chip
// inlines there now (the STM32F103's disconnect, the nRF52840's nrf_pause) would stay calls.
__attribute__((noreturn, always_inline)) static inline void armv7m_usb_system_reset(void)
{
    __asm__ volatile("dsb" ::: "memory");
    *(volatile u32 *)ARMV7M_AIRCR_ADDRESS = ARMV7M_AIRCR_SYSRESETREQ;
    __asm__ volatile("dsb" ::: "memory");
    for (;;)
    {
    }
}

#endif
