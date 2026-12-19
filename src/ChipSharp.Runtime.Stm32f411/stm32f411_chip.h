// ChipSharp runtime for the STM32F411CE: what the runtime's C files share (the chip's registers, interrupts and pins, the
// clocks, the ports' registers by pin, the hooks of the interrupts the runtime takes). Only the runtime's own files
// include it; the hardware contract's functions are in stm32f411_runtime.c (the clock at 96 MHz, the alarm on TIM5,
// what runs before the program stops), stm32f411_pins.c (pins, pulls, the pin event), stm32f411_usart.c (USART1: the
// console both ways, Uart, the uart event), stm32f411_i2c.c (I2C1), stm32f411_spi.c (SPI1), stm32f411_adc.c (ADC1) and
// stm32f411_pwm.c (PWM on TIM1-TIM4), on the ARMv7-M base's (armv7m.h: the start-up, SysTick's microseconds, the
// delays, the clock, the timer event, the failures). The facts and their sources are in targets/chip/stm32f411ce.json:
// ST's RM0383 (Rev 4), DS10314 (Rev 8), PM0214 (Rev 10) and ES0287 (Rev 6).
//
// Interrupts. Every one the runtime turns on has the lowest priority (the base's start-up), so none preempts another.
// The runtime's (each enabled in the NVIC only once something uses it; RM0383 Table 37):
//
//   50            TIM5: its channel 1's compare, the alarm (the end of a delay, the timer event's time),
//                 stm32f411_runtime.c, which runs the timer event's method (chipsharp_isr_irq86, the base's) when its time
//                 has come
//   6-10, 23, 40  EXTI0-EXTI4, EXTI9_5, EXTI15_10: a watched pin's edge, then the pin event's method, chipsharp_isr_irq87
//   37            USART1: a byte received, which the runtime puts in the buffer; then, on a watched port, the uart event's
//                 method, chipsharp_isr_irq88
//
// The events are numbered past the NVIC's 86 (targets/chip/stm32f411ce.json's "interrupts", as the Blue Pill's): their
// interrupts are the runtime's, which find out whether the event happened and then call the method's entry, an
// ordinary function.

#ifndef STM32F411_CHIP_H
#define STM32F411_CHIP_H

#include "armv7m.h"
#include "stm32f411ce_registers.h"
#include "stm32f411ce_interrupts.h"
#include "stm32f411ce_pins.h"

// The clocks the start-up sets (stm32f411_runtime.c; the constants of chips/stm32f411ce.json): HCLK, the core's and
// SysTick's; PCLK1 (APB1: I2C1); PCLK2 (APB2: USART1, SPI1, ADC1); the timers' (TIM1-TIM5)
#define STM32_HCLK_HZ 96000000u
#define STM32_PCLK1_HZ 48000000u
#define STM32_PCLK2_HZ 96000000u
#define STM32_TIMER_HZ 96000000u

// The pins a program may use: PA0-PA15 but PA13 and PA14, the debug port's SWDIO and SWCLK; PB0-PB10 and PB12-PB15 (the
// UFQFPN48 has no PB11); PC13-PC15. Not PH0 and PH1 (112, 113), the crystal's (DS10314 Table 8). A number no usable pin
// has is ignored, as a pin the chip lacks. On a board whose console is the USB port (stm32f411_usb.c: the build has
// stm32f411_usb_console.h), not PA11 and PA12 either, its D- and D+
#if !__has_include("stm32f411_usb_console.h")
#define STM32_USABLE_PINS 0x0000e000f7ff9fffull
#else
#define STM32F411_USB_CONSOLE 1
#define STM32_USABLE_PINS 0x0000e000f7ff87ffull
#endif
#define STM32_IS_USABLE(pin) ((pin) >= 0 && (pin) < 48 && ((STM32_USABLE_PINS >> (pin)) & 1u) != 0)

// A pin's port registers: GPIOA at 0x40020000, GPIOB 0x40020400, GPIOC 0x40020800 (and GPIOH 0x40021C00), 0x400 apart
// by the port's place in the memory map (pin >> 4: A 0, B 1, C 2; RM0383 Table 1), the same codes as SYSCFG_EXTICR's
// (0000 PA, 0001 PB, 0010 PC, ..., 0111 PH: RM0383 7.2.3). The registers' offsets: RM0383 8.4.1-8.4.10
#define STM32_PORT(pin) (0x40020000u + 0x400u * ((u32)(pin) >> 4))
#define STM32_GPIO(pin, offset) (*(volatile u32 *)(STM32_PORT(pin) + (offset)))
#define STM32_MODER(pin) STM32_GPIO(pin, 0x00u)
#define STM32_OTYPER(pin) STM32_GPIO(pin, 0x04u)
#define STM32_OSPEEDR(pin) STM32_GPIO(pin, 0x08u)
#define STM32_PUPDR(pin) STM32_GPIO(pin, 0x0cu)
#define STM32_IDR(pin) STM32_GPIO(pin, 0x10u)
#define STM32_ODR(pin) STM32_GPIO(pin, 0x14u)
#define STM32_BSRR(pin) STM32_GPIO(pin, 0x18u)
#define STM32_AFR(pin) STM32_GPIO(pin, ((u32)(pin) & 8u) != 0 ? 0x24u : 0x20u) // AFRL pins 0-7, AFRH 8-15
#define STM32_BIT(pin) ((u32)(pin) & 15u)
#define STM32_MASK(pin) (1u << STM32_BIT(pin))
#define STM32_RESET(pin) (1u << (16u + STM32_BIT(pin))) // BSRR's reset bit of the pin

// MODER's two bits a pin (RM0383 8.4.1)
#define STM32_MODE_INPUT 0u
#define STM32_MODE_OUTPUT 1u
#define STM32_MODE_ALTERNATE 2u
#define STM32_MODE_ANALOG 3u

// PUPDR's two bits a pin (RM0383 8.4.4)
#define STM32_PULL_NONE 0u
#define STM32_PULL_UP 1u
#define STM32_PULL_DOWN 2u

// OSPEEDR's two bits a pin (RM0383 8.4.3; DS10314 Table 55 has each speed's most). PC13-PC15 switch at 2 MHz at most
// (DS10314 Table 8, note 2): plain outputs keep the low speed the reset gives them
#define STM32_SPEED_LOW 0u
#define STM32_SPEED_MEDIUM 1u
#define STM32_SPEED_HIGH 3u

// Two bits of a pin in a port register of two bits a pin (MODER, OSPEEDR, PUPDR), with the runtime's interrupts masked:
// a handler may change another pin of the port.
static inline void stm32_set_two(volatile u32 *reg, chipsharp_i32 pin, u32 bits)
{
    u32 shift = 2u * STM32_BIT(pin);
    u32 mask = armv7m_mask();
    *reg = (*reg & ~(3u << shift)) | (bits << shift);
    armv7m_unmask(mask);
}

// The pin's mode (MODER).
static inline void stm32_mode(chipsharp_i32 pin, u32 mode)
{
    stm32_set_two(&STM32_MODER(pin), pin, mode);
}

// The pin a push-pull output (OTYPER's 0, which a bus's open-drain pin may have left, then MODER's 01).
static inline void stm32_output(chipsharp_i32 pin)
{
    u32 shift = 2u * STM32_BIT(pin);
    u32 mask = armv7m_mask();
    STM32_OTYPER(pin) &= ~STM32_MASK(pin);
    STM32_MODER(pin) = (STM32_MODER(pin) & ~(3u << shift)) | (STM32_MODE_OUTPUT << shift);
    armv7m_unmask(mask);
}

// The pin's pull (PUPDR).
static inline void stm32_pull(chipsharp_i32 pin, u32 pull)
{
    stm32_set_two(&STM32_PUPDR(pin), pin, pull);
}

// The pin a peripheral's: its alternate function af (AFRL or AFRH, four bits a pin: RM0383 8.4.9, 8.4.10), push-pull
// or open-drain (OTYPER, 8.4.2), at a speed (OSPEEDR), with no pull; then MODER's 10 (RM0383 8.3.2's three steps,
// MODER last, so that the pin is never another alternate function's on the way).
static inline void stm32_alternate(chipsharp_i32 pin, u32 af, u32 open_drain, u32 speed)
{
    u32 bit = STM32_BIT(pin);
    u32 shift = 4u * (bit & 7u);
    u32 mask = armv7m_mask();
    STM32_AFR(pin) = (STM32_AFR(pin) & ~(0xfu << shift)) | (af << shift);
    STM32_OTYPER(pin) = open_drain != 0 ? STM32_OTYPER(pin) | (1u << bit) : STM32_OTYPER(pin) & ~(1u << bit);
    STM32_OSPEEDR(pin) = (STM32_OSPEEDR(pin) & ~(3u << (2u * bit))) | (speed << (2u * bit));
    STM32_PUPDR(pin) &= ~(3u << (2u * bit));
    STM32_MODER(pin) = (STM32_MODER(pin) & ~(3u << (2u * bit))) | (STM32_MODE_ALTERNATE << (2u * bit));
    armv7m_unmask(mask);
}

// A peripheral's clock on (an RCC enable register's bits), with the runtime's interrupts masked, then the register read
// back: ES0287 2.2.7, "Delay after an RCC peripheral clock enabling", whose workaround the read is, so that the
// peripheral's registers are written only once its clock runs.
static inline void stm32_clock_on(volatile u32 *enable, u32 bits)
{
    u32 mask = armv7m_mask();
    *enable |= bits;
    (void)*enable;
    armv7m_unmask(mask);
}

// The entries of the program's [Interrupt] methods the runtime calls, by the numbers of the target's "interrupts" table
// (the timer event's is the base's, CHIPSHARP_ARMV7M_TIMER_EVENT)
#define PIN_EVENT chipsharp_isr_irq87
#define UART_EVENT chipsharp_isr_irq88
void PIN_EVENT(void);
void UART_EVENT(void);

// A failure of the program's use of the hardware (armv7m_console_failures.c): "Unhandled exception. " and text with n0
// to n3 in place of {0} to {3}, as string.Format writes them; the program stops
__attribute__((noreturn)) void chipsharp_hardware_failure(const char *text, int n0, int n1, int n2, int n3);

// ---- In stm32f411_usart.c ----------------------------------------------------------------------------------------------

// USART1 runs (its clock on, RCC_APB2ENR.USART1EN, and set up) once the console, Uart.Open or Console.Read has started
// it: the runtime's own flag, not RCC_APB2ENR read back, so that what it does depends on nothing but what it wrote
extern volatile u8 stm32_usart_started;
#define STM32_USART_STARTED() (stm32_usart_started != 0)

#endif
