// ChipSharp runtime for the nRF52840: what the runtime's C files share (the chip's registers, interrupts and pins, the
// pins' registers by number, the time's microseconds, EasyDMA's RAM, the hooks of the interrupts the runtime takes).
// Only the runtime's own files include it; the hardware contract's functions are in nrf52840_runtime.c (the start-up,
// the time and the alarm on TIMER1, what runs before the program stops), nrf52840_pins.c (pins, pulls, the pin event on
// GPIOTE), nrf52840_uarte.c (UARTE0: the console both ways, Uart, the uart event), nrf52840_twim.c (TWIM0),
// nrf52840_spim.c (SPIM2), nrf52840_saadc.c (the SAADC and TEMP) and nrf52840_pwm.c (PWM0-PWM3), on the ARMv7-M base's
// (armv7m.h: the start-up, the delays, the clock, the timer event, the failures). The facts and their sources are in
// targets/chip/nrf52840.json: Nordic's nRF52840 Product Specification (PS v1.11) and its MDK (nrfx v4.7.1).
//
// Interrupts. Every one the runtime turns on has the lowest priority (the base's start-up), so none preempts another.
// The runtime's (each enabled in the NVIC only once something uses it, but TIMER1's):
//
//   9   TIMER1: CC[1]'s compare, the alarm (the end of a delay, the timer event's time), and CC[2]'s, a round of the
//       microseconds' 32 bits; nrf52840_runtime.c, which runs the timer event's method (chipsharp_isr_irq48, the
//       base's) when its time has come
//   6   GPIOTE: a watched pin's IN event, then the pin event's method, chipsharp_isr_irq49
//   2   UARTE0: a byte received (ENDRX), which the runtime puts in the buffer; then, on a watched port, the uart
//       event's method, chipsharp_isr_irq50
//   39  USBD, and 0 (CLOCK_POWER) for POWER's USB events: only on a board whose console is the USB port
//       (nrf52840_usb.c, "nrf52840-supermini-usb")
//
// The events are numbered past the NVIC's 48 (targets/chip/nrf52840.json's "interrupts", as the Blue Pill's): their
// interrupts are the runtime's, which find out whether the event happened and then call the method's entry.
//
// Events and the write buffer. A peripheral's EVENTS_ register is cleared by writing 0 to it; an interrupt handler that
// returns right after the write may see its interrupt again, as the write has not reached the peripheral yet (the
// Cortex-M4's write buffer): NRF_CLEAR writes the 0 and reads the register back, which waits for it.

#ifndef NRF52840_CHIP_H
#define NRF52840_CHIP_H

#include "armv7m.h"
#include "nrf52840_registers.h"
#include "nrf52840_interrupts.h"
#include "nrf52840_pins.h"

// The CPU's clock (PS "CPU": always 64 MHz) and the peripherals' (HFCLK's 16 MHz)
#define NRF_CPU_HZ 64000000u
#define NRF_PCLK_HZ 16000000u

// An event's register cleared, and read back so that the write has reached the peripheral before the handler returns
#define NRF_CLEAR(event) do { (event) = 0; (void)(event); } while (0)

// A task started: a 1 written to its TASKS_ register
#define NRF_TRIGGER(task) ((task) = 1u)

// The pins: P0.00-P0.31 are 0-31, P1.00-P1.15 32-47 (port * 32 + bit, as Nordic numbers them). A pin's port registers
// from its number: P0's at 0x50000000, P1's at 0x50000300 (PS "GPIO": OUT 0x504, OUTSET 0x508, OUTCLR 0x50C, IN 0x510,
// DIR 0x514, PIN_CNF[n] 0x700 + 4n); its PSEL value, the number itself (PIN in bits 4-0, PORT in bit 5)
#define NRF_PORT_BASE(pin) (0x50000000u + 0x300u * ((u32)(pin) >> 5))
#define NRF_OUT(pin) (*(volatile u32 *)(NRF_PORT_BASE(pin) + 0x504u))
#define NRF_OUTSET(pin) (*(volatile u32 *)(NRF_PORT_BASE(pin) + 0x508u))
#define NRF_OUTCLR(pin) (*(volatile u32 *)(NRF_PORT_BASE(pin) + 0x50cu))
#define NRF_IN(pin) (*(volatile u32 *)(NRF_PORT_BASE(pin) + 0x510u))
#define NRF_PIN_CNF(pin) (*(volatile u32 *)(NRF_PORT_BASE(pin) + 0x700u + 4u * ((u32)(pin) & 31u)))
#define NRF_MASK(pin) (1u << ((u32)(pin) & 31u))

// PIN_CNF's settings the runtime uses (P0_PIN_CNF0's fields: every pin's are the same)
#define NRF_CNF_INPUT P0_PIN_CNF0_DIR_Input
#define NRF_CNF_OUTPUT P0_PIN_CNF0_DIR_Output
#define NRF_CNF_DISCONNECT P0_PIN_CNF0_INPUT_Disconnect
#define NRF_CNF_PULL_UP P0_PIN_CNF0_PULL_Pullup
#define NRF_CNF_PULL_DOWN P0_PIN_CNF0_PULL_Pulldown
#define NRF_CNF_OPEN_DRAIN P0_PIN_CNF0_DRIVE_S0D1

// The pins a program may use: the package's 48, but those UICR gives to something else (nrf52840_runtime.c reads it at
// start-up): P0.18 when PSELRESET makes it the reset pin, P0.09 and P0.10 while NFCPINS keeps them the NFC antenna's.
// A number no usable pin has is ignored, as a pin the chip lacks.
extern u64 nrf_usable_pins;
#define NRF_IS_USABLE(pin) ((pin) >= 0 && (pin) <= 47 && ((nrf_usable_pins >> (pin)) & 1u) != 0)

// A pin's configuration written whole: PIN_CNF has nothing of another pin, so no masking is needed.
static inline void nrf_configure(chipsharp_i32 pin, u32 config)
{
    NRF_PIN_CNF(pin) = config;
}

// EasyDMA reads and writes the Data RAM alone (PS "EasyDMA": a pointer elsewhere, the flash, gives a HardFault or
// corrupts RAM): a buffer of the program's in flash (a constant array, a u8 string) is copied into RAM first.
#define NRF_RAM_START 0x20000000u
#define NRF_RAM_END 0x20040000u
static inline u32 nrf_in_ram(const void *data, u32 count)
{
    u32 address = (u32)(__UINTPTR_TYPE__)data;
    return address >= NRF_RAM_START && address <= NRF_RAM_END && count <= NRF_RAM_END - address;
}

// The entries of the program's [Interrupt] methods the runtime calls, by the numbers of the target's "interrupts" table
// (the timer event's is the base's, CHIPSHARP_ARMV7M_TIMER_EVENT)
#define PIN_EVENT chipsharp_isr_irq49
#define UART_EVENT chipsharp_isr_irq50
void PIN_EVENT(void);
void UART_EVENT(void);

// A failure of the program's use of the hardware (armv7m_console_failures.c): "Unhandled exception. " and text with n0
// to n3 in place of {0} to {3}, as string.Format writes them; the program stops
__attribute__((noreturn)) void chipsharp_hardware_failure(const char *text, int n0, int n1, int n2, int n3);

// Waits the microseconds given, polling the clock (a delay would sleep, which it must not with interrupts masked).
static inline void nrf_pause(u32 microseconds)
{
    u64 end = armv7m_microseconds() + microseconds;
    while (armv7m_microseconds() < end)
    {
    }
}

// ---- In nrf52840_uarte.c
// -----------------------------------------------------------------------------------------------

// What UARTE0 still sends goes out (chipsharp_before_halt, before the program stops)
void nrf_uarte_finish(void);

#endif
