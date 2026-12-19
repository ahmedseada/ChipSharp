// ChipSharp runtime for the STM32F103C8: what the runtime's C files share (the chip's registers, interrupts and pins, the
// clocks, the ports' registers by pin, the hooks of the interrupts the runtime takes). Only the runtime's own files
// include it; the hardware contract's functions are in stm32f103_runtime.c (the clock at 72 MHz, the alarm on TIM4,
// what runs before the program stops), stm32f103_pins.c (pins, pulls, the pin event), stm32f103_usart.c (USART1: the
// console both ways, Uart, the uart event), stm32f103_i2c.c (I2C1), stm32f103_spi.c (SPI1), stm32f103_adc.c (ADC1) and
// stm32f103_pwm.c (PWM on TIM1-TIM3), on the ARMv7-M base's (armv7m.h: the start-up, SysTick's microseconds, the
// delays, the clock, the timer event, the failures). The facts and their sources are in targets/chip/stm32f103c8.json:
// ST's RM0008 (Rev 21), DS5319 (Rev 20) and PM0056 (Rev 7).
//
// Interrupts. Every one the runtime turns on has the lowest priority (the base's start-up), so none preempts another.
// The runtime's (each enabled in the NVIC only once something uses it):
//
//   30            TIM4: its channel 1's compare, the alarm (the end of a delay, the timer event's time; never armed more
//                 than 50 ms ahead), stm32f103_runtime.c, which runs the timer event's method (chipsharp_isr_irq43, the
//                 base's) when its time has come
//   6-10, 23, 40  EXTI0-EXTI4, EXTI9_5, EXTI15_10: a watched pin's edge, then the pin event's method, chipsharp_isr_irq44
//   37            USART1: a byte received, which the runtime puts in the buffer; then, on a watched port, the uart event's
//                 method, chipsharp_isr_irq45
//
// The events are numbered past the NVIC's 43 (targets/chip/stm32f103c8.json's "interrupts", as the Uno's and the
// CH32V003's): their interrupts are the runtime's, which find out whether the event happened and then call the method's
// entry, an ordinary function.

#ifndef STM32F103_CHIP_H
#define STM32F103_CHIP_H

#include "armv7m.h"
#include "stm32f103c8_registers.h"
#include "stm32f103c8_interrupts.h"
#include "stm32f103c8_pins.h"

// The clocks the start-up sets (stm32f103_runtime.c; the constants of chips/stm32f103c8.json): HCLK, the core's and
// SysTick's; PCLK1 (APB1: I2C1); PCLK2 (APB2: USART1, SPI1); the timers' (TIM1-TIM4)
#define STM32_HCLK_HZ 72000000u
#define STM32_PCLK1_HZ 36000000u
#define STM32_PCLK2_HZ 72000000u
#define STM32_TIMER_HZ 72000000u

#if __has_include("stm32f103_usb_console.h")
// the board's console is its USB port ("consolePort": "usb", stm32f103_usb.c): the marker the runtime's files test
#define STM32F103_USB_CONSOLE 1 // the build's marker of the USB console (Stm32f103Runtime adds it for such a board alone)
#endif

// The pins a program may use: the package's (stm32f103c8_pins.h) but PA13 and PA14, the debug port's SWDIO and SWCLK,
// and PD0 and PD1, the crystal's (RM0008 9.3.5; DS5319 Table 5): a number no usable pin has is ignored, as a pin the chip
// lacks
#if defined(STM32F103_USB_CONSOLE)
// ... and PA11 and PA12, the USB port's D- and D+, which the USB peripheral takes as soon as it is on (RM0008 Table 29:
// "As soon as the USB is enabled, these pins are automatically connected to the USB internal transceiver")
#define STM32_USABLE_PINS (STM32F103C8_PINS & ~((1ull << STM32F103C8_PIN_PA11) | (1ull << STM32F103C8_PIN_PA12) \
    | (1ull << STM32F103C8_PIN_PA13) | (1ull << STM32F103C8_PIN_PA14) | (1ull << STM32F103C8_PIN_PD0) \
    | (1ull << STM32F103C8_PIN_PD1)))
#else
#define STM32_USABLE_PINS (STM32F103C8_PINS & ~((1ull << STM32F103C8_PIN_PA13) | (1ull << STM32F103C8_PIN_PA14) \
    | (1ull << STM32F103C8_PIN_PD0) | (1ull << STM32F103C8_PIN_PD1)))
#endif
#define STM32_IS_USABLE(pin) ((pin) >= 0 && (pin) <= 49 && ((STM32_USABLE_PINS >> (pin)) & 1u) != 0)

// A pin's port registers: GPIOA at 0x40010800, GPIOB 0x40010C00, GPIOC 0x40011000, GPIOD 0x40011400, 0x400 apart by the
// port's letter (pin >> 4: A 0, B 1, C 2, D 3), the same order as AFIO_EXTICR's port codes (0000 PA, 0001 PB, ...;
// RM0008 9.4.3). CRL holds pins 0-7, CRH 8-15, four bits each (RM0008 9.2.1, 9.2.2)
#define STM32_PORT(pin) (0x40010800u + 0x400u * ((u32)(pin) >> 4))
#define STM32_CR(pin) (*(volatile u32 *)(STM32_PORT(pin) + (((u32)(pin) & 8u) != 0 ? 0x04u : 0x00u)))
#define STM32_IDR(pin) (*(volatile u32 *)(STM32_PORT(pin) + 0x08u))
#define STM32_ODR(pin) (*(volatile u32 *)(STM32_PORT(pin) + 0x0cu))
#define STM32_BSRR(pin) (*(volatile u32 *)(STM32_PORT(pin) + 0x10u))
#define STM32_BRR(pin) (*(volatile u32 *)(STM32_PORT(pin) + 0x14u))
#define STM32_MASK(pin) (1u << ((u32)(pin) & 15u))
#define STM32_SHIFT(pin) (4u * ((u32)(pin) & 7u))

// A pin's four bits of CRL or CRH (RM0008 9.1, Table 20): MODE (1:0) 00 input, 01 output at up to 10 MHz, 10 at 2 MHz,
// 11 at 50 MHz; CNF (3:2) of an input 00 analog, 01 floating, 10 with a pull (ODR's bit: 1 up, 0 down), of an output 00
// push-pull, 01 open-drain, 10 a peripheral's push-pull, 11 a peripheral's open-drain. PC13-PC15 switch at 2 MHz at most
// (DS5319 Table 5, note 5): an output there is a 2 MHz one
#define STM32_CFG_ANALOG 0x0u
#define STM32_CFG_FLOATING 0x4u
#define STM32_CFG_PULL 0x8u
#define STM32_CFG_OUTPUT 0x1u
#define STM32_CFG_OUTPUT_SLOW 0x2u
#define STM32_CFG_ALTERNATE 0x9u
#define STM32_CFG_ALTERNATE_FAST 0xbu
#define STM32_CFG_ALTERNATE_OPEN_DRAIN 0xdu
#define STM32_CFG_OUTPUT_FOR(pin) ((pin) >= STM32F103C8_PIN_PC13 && (pin) <= STM32F103C8_PIN_PC15 \
    ? STM32_CFG_OUTPUT_SLOW : STM32_CFG_OUTPUT)

// A pin's four bits of CRL or CRH, with the runtime's interrupts masked: a handler may change another pin of the port.
static inline void stm32_configure(chipsharp_i32 pin, u32 bits)
{
    u32 shift = STM32_SHIFT(pin);
    u32 mask = armv7m_mask();
    STM32_CR(pin) = (STM32_CR(pin) & ~(0xfu << shift)) | (bits << shift);
    armv7m_unmask(mask);
}

// The entries of the program's [Interrupt] methods the runtime calls, by the numbers of the target's "interrupts" table
// (the timer event's is the base's, CHIPSHARP_ARMV7M_TIMER_EVENT)
#define PIN_EVENT chipsharp_isr_irq44
#define UART_EVENT chipsharp_isr_irq45
void PIN_EVENT(void);
void UART_EVENT(void);

// A failure of the program's use of the hardware (armv7m_console_failures.c): "Unhandled exception. " and text with n0
// to n3 in place of {0} to {3}, as string.Format writes them; the program stops
__attribute__((noreturn)) void chipsharp_hardware_failure(const char *text, int n0, int n1, int n2, int n3);

// ---- In stm32f103_usart.c ----------------------------------------------------------------------------------------------

// USART1 runs (its clock on, RCC_APB2ENR.USART1EN, and set up) once the console, Uart.Open or Console.Read has started
// it: the runtime's own flag, not RCC_APB2ENR read back, so that what it does depends on nothing but what it wrote
extern volatile u8 stm32_usart_started;
#define STM32_USART_STARTED() (stm32_usart_started != 0)

#endif
