// ChipSharp runtime for the STM32H743: what the runtime's C files share (the chip's registers, interrupts and pins, the
// clocks, the ports' registers by pin, the hooks of the interrupts the runtime takes). Only the runtime's own files
// include it; the hardware contract's functions are in stm32h743_runtime.c (the supply, the clock at 400 MHz, the
// I-cache, the alarm on TIM5, what runs before the program stops), stm32h743_pins.c (pins, pulls, the pin event),
// stm32h743_usart.c (USART1: the console both ways, Uart, the uart event), stm32h743_i2c.c (I2C1), stm32h743_spi.c
// (SPI1 and SPI4), stm32h743_adc.c (ADC1, ADC3's temperature sensor) and stm32h743_pwm.c (PWM on TIM1-TIM4), on the
// ARMv7-M base's (armv7m.h: the start-up, SysTick's microseconds, the delays, the clock, the timer event, the
// failures). The facts and their sources are in targets/chip/stm32h743vi.json: ST's RM0433, DS12110 (Rev 11), PM0253
// (Rev 6) and ES0392 (Rev 16).
//
// Interrupts. Every one the runtime turns on has the lowest priority (the base's start-up), so none preempts another.
// The runtime's (each enabled in the NVIC only once something uses it):
//
//   50            TIM5: its channel 1's compare, the alarm (the end of a delay, the timer event's time; never armed more
//                 than 50 ms ahead), stm32h743_runtime.c, which runs the timer event's method (chipsharp_isr_irq150, the
//                 base's) when its time has come
//   6-10, 23, 40  EXTI0-EXTI4, EXTI9_5, EXTI15_10: a watched pin's edge, then the pin event's method, chipsharp_isr_irq151
//   37            USART1: a byte received, which the runtime puts in the buffer; then, on a watched port, the uart event's
//                 method, chipsharp_isr_irq152
//
// The events are numbered past the NVIC's 150 (targets/chip/stm32h743vi.json's "interrupts", as the Blue Pill's): their
// interrupts are the runtime's, which find out whether the event happened and then call the method's entry, an
// ordinary function.

#ifndef STM32H743_CHIP_H
#define STM32H743_CHIP_H

#include "armv7m.h"
#include "stm32h743vi_registers.h"
#include "stm32h743vi_interrupts.h"
#include "stm32h743vi_pins.h"

// ---- The board ---------------------------------------------------------------------------------------------------

// A board that differs from the WeAct MiniSTM32H743 the runtime's defaults are made for (a 25 MHz crystal, USART1 on PA9
// and PA10 as the console, the LQFP100 package's ports A-E) has stm32h743_board.h in its build (native Ethernet B:
// Stm32h743Runtime.BoardHeader writes it from the board's file); every other board's build has none, and its code is as
// it was. What it may define:
//   STM32H743_PIN_LAST       the last pin of the package's ports: 111 on the LQFP144 (ports A-G), 79 here
//   STM32H743_GPIO_FG        1: ports F and G are there, and their clocks go on with the others
//   STM32H743_HSE_BYPASS     1: the HSE is a clock from outside on PH0 (HSEBYP), not a crystal (RM0433 8.7.2, RCC_CR)
//   STM32H743_BOARD_PLL_M, _N  PLL1's divider and multiplier for that HSE, the VCO at 800 MHz as with the crystal's
//   STM32H743_UART0_USART3   1: serial port 0 and the console are USART3 on PD8 (TX) and PD9 (RX), AF7 (DS12110
//                            Table 9), not USART1 on PA9 and PA10: the same registers at USART3's address (RM0433 48)
#if __has_include("stm32h743_board.h")
#include "stm32h743_board.h"
#endif

#ifndef STM32H743_PIN_LAST
#define STM32H743_PIN_LAST 79
#endif

#ifdef STM32H743_BOARD_PLL_M
#undef STM32H743_PLL_M
#undef STM32H743_PLL_N
#define STM32H743_PLL_M STM32H743_BOARD_PLL_M
#define STM32H743_PLL_N STM32H743_BOARD_PLL_N
#endif

// The clocks the start-up sets (stm32h743_runtime.c; the constants of chips/stm32h743vi.json): SYSCLK, the core's and
// SysTick's; HCLK (the AXI and AHB buses); PCLK, every APB's (APB1: I2C1, TIM2-TIM5; APB2: USART1, SPI1, SPI4, TIM1;
// APB4: SYSCFG); the timers' (TIM1-TIM5: twice their APB's, RCC_CFGR.TIMPRE 0 with the APB prescalers / 2); the kernel
// clocks the runtime uses: USART1's and SPI4's rcc_pclk2 and I2C1's rcc_pclk1 (the reset values of RCC_D2CCIP2R's
// USART16SEL and I2C123SEL, RCC_D2CCIP1R's SPI45SEL), SPI1's pll1_q_ck (SPI123SEL's reset value), and the ADCs' per_ck,
// the HSI at 64 MHz (RCC_D1CCIPR.CKPERSEL 00, its reset value; RCC_D3CCIPR.ADCSEL 10, stm32h743_adc.c)
#define STM32_SYSCLK_HZ 400000000u
#define STM32_HCLK_HZ 200000000u
#define STM32_PCLK_HZ 100000000u
#define STM32_TIMER_HZ 200000000u
#define STM32_USART1_KERNEL_HZ STM32_PCLK_HZ
#define STM32_I2C1_KERNEL_HZ STM32_PCLK_HZ
#define STM32_SPI1_KERNEL_HZ 100000000u    // pll1_q_ck: the 800 MHz VCO / 8
#define STM32_SPI4_KERNEL_HZ STM32_PCLK_HZ
#define STM32_PER_CK_HZ 64000000u          // the HSI, undivided (RCC_CR.HSIDIV 00)

// The debug unit (RM0433 60.5.8; CMSIS's DBGMCU_TypeDef: not in ST's SVD): DBGMCU_IDC, the device's ID (DEV_ID 0x450,
// bits 11-0) and its silicon revision (REV_ID, bits 31-16: 0x1003 Y, 0x2003 V, ES0392 Table 2); DBGMCU_CR's DBGSLEEP_D1
// (bit 0) keeps the CPU's clock running while it sleeps (CSleep)
#define DBGMCU_IDC (*(volatile u32 *)0x5C001000u)
#define DBGMCU_CR (*(volatile u32 *)0x5C001004u)
#define DBGMCU_CR_DBGSLEEP_D1 (1u << 0)
#define STM32_REVISION() (DBGMCU_IDC >> 16)

// The Cortex-M7's caches (PM0253 4.8.5, Table 50 and Table 77): SCB_CCR's IC (bit 17) and DC (bit 16), the SVD's, turn
// the I-cache and the D-cache on; ICIALLU (not in the SVD) invalidates the whole I-cache
#define SCB_ICIALLU (*(volatile u32 *)0xE000EF50u)

// ---- The pins --------------------------------------------------------------------------------------------------

// The pins a program may use: the package's ports A-E (pins 0-79; PH0 and PH1, 112 and 113, are the HSE crystal's), or
// A-G on a board of the LQFP144 (pins 0-111: STM32H743_PIN_LAST), but PA13 and PA14, the debug port's SWDIO and SWCLK
// (DS12110 Table 9): a number no usable pin has is ignored, as a pin the chip lacks. On a board whose console is the USB
// port (stm32h743_usb.c: the build has stm32h743_usb_console.h), not PA11 and PA12 either, its D- and D+
#if !__has_include("stm32h743_usb_console.h")
#define STM32_IS_USABLE(pin) ((pin) >= 0 && (pin) <= STM32H743_PIN_LAST && (pin) != STM32H743VI_PIN_PA13 \
    && (pin) != STM32H743VI_PIN_PA14)
#else
#define STM32H743_USB_CONSOLE 1
#define STM32_IS_USABLE(pin) ((pin) >= 0 && (pin) <= STM32H743_PIN_LAST && (pin) != STM32H743VI_PIN_PA13 \
    && (pin) != STM32H743VI_PIN_PA14 && (pin) != STM32H743VI_PIN_PA11 && (pin) != STM32H743VI_PIN_PA12)
#endif

// A pin's port registers: GPIOA at 0x58020000, then 0x400 apart by the port's letter (pin >> 4: A 0, B 1, C 2, D 3, E 4,
// H 7), the same order as SYSCFG_EXTICR's port codes (0000 PA, 0001 PB, ...) and RCC_AHB4ENR's GPIOxEN bits (CMSIS
// GPIOx_BASE; RM0433's GPIO register map)
#define STM32_PORT(pin) (0x58020000u + 0x400u * ((u32)(pin) >> 4))
#define STM32_MODER(pin) (*(volatile u32 *)(STM32_PORT(pin) + 0x00u))
#define STM32_OTYPER(pin) (*(volatile u32 *)(STM32_PORT(pin) + 0x04u))
#define STM32_OSPEEDR(pin) (*(volatile u32 *)(STM32_PORT(pin) + 0x08u))
#define STM32_PUPDR(pin) (*(volatile u32 *)(STM32_PORT(pin) + 0x0cu))
#define STM32_IDR(pin) (*(volatile u32 *)(STM32_PORT(pin) + 0x10u))
#define STM32_ODR(pin) (*(volatile u32 *)(STM32_PORT(pin) + 0x14u))
#define STM32_BSRR(pin) (*(volatile u32 *)(STM32_PORT(pin) + 0x18u))
#define STM32_AFR(pin) (*(volatile u32 *)(STM32_PORT(pin) + (((u32)(pin) & 8u) != 0 ? 0x24u : 0x20u)))
#define STM32_BIT(pin) ((u32)(pin) & 15u)
#define STM32_MASK(pin) (1u << STM32_BIT(pin))

// MODER's two bits a pin: input, output, a peripheral's (alternate function), analog (after reset every pin but the debug
// port's is analog); PUPDR's: no pull, up, down; OSPEEDR's: low, medium, high, very high (RM0433's GPIO chapter)
#define STM32_MODE_INPUT 0u
#define STM32_MODE_OUTPUT 1u
#define STM32_MODE_ALTERNATE 2u
#define STM32_MODE_ANALOG 3u
#define STM32_PULL_NONE 0u
#define STM32_PULL_UP 1u
#define STM32_PULL_DOWN 2u
#define STM32_SPEED_LOW 0u
#define STM32_SPEED_HIGH 2u
#define STM32_SPEED_VERY_HIGH 3u

// A pin's two bits of MODER, PUPDR or OSPEEDR (at 2 * bit), with the runtime's interrupts masked: a handler may change
// another pin of the port.
static inline void stm32_field2(volatile u32 *reg, chipsharp_i32 pin, u32 value)
{
    u32 shift = 2u * STM32_BIT(pin);
    u32 mask = armv7m_mask();
    *reg = (*reg & ~(3u << shift)) | (value << shift);
    armv7m_unmask(mask);
}

static inline void stm32_mode(chipsharp_i32 pin, u32 mode) { stm32_field2(&STM32_MODER(pin), pin, mode); }
static inline void stm32_pull(chipsharp_i32 pin, u32 pull) { stm32_field2(&STM32_PUPDR(pin), pin, pull); }
static inline void stm32_speed(chipsharp_i32 pin, u32 speed) { stm32_field2(&STM32_OSPEEDR(pin), pin, speed); }

// A pin given to a peripheral: its alternate function af (0-15, DS12110 Table 10) in AFRL or AFRH, push-pull or
// open-drain (OTYPER), at speed, with pull; then MODER 10, as ST's HAL_GPIO_Init orders it (AFR before MODER), so that
// the pin never drives another function's level.
static inline void stm32_alternate(chipsharp_i32 pin, u32 af, int open_drain, u32 speed, u32 pull)
{
    u32 mask = armv7m_mask();
    u32 shift = 4u * ((u32)pin & 7u);
    STM32_AFR(pin) = (STM32_AFR(pin) & ~(0xfu << shift)) | ((af & 0xfu) << shift);
    STM32_OTYPER(pin) = open_drain ? STM32_OTYPER(pin) | STM32_MASK(pin) : STM32_OTYPER(pin) & ~STM32_MASK(pin);
    armv7m_unmask(mask);
    stm32_speed(pin, speed);
    stm32_pull(pin, pull);
    stm32_mode(pin, STM32_MODE_ALTERNATE);
}

// ---- Events and failures -------------------------------------------------------------------------------------------

// The entries of the program's [Interrupt] methods the runtime calls, by the numbers of the target's "interrupts" table
// (the timer event's is the base's, CHIPSHARP_ARMV7M_TIMER_EVENT)
#define PIN_EVENT chipsharp_isr_irq151
#define UART_EVENT chipsharp_isr_irq152
void PIN_EVENT(void);
void UART_EVENT(void);

// A failure of the program's use of the hardware (armv7m_console_failures.c): "Unhandled exception. " and text with n0
// to n3 in place of {0} to {3}, as string.Format writes them; the program stops
__attribute__((noreturn)) void chipsharp_hardware_failure(const char *text, int n0, int n1, int n2, int n3);

// ---- In stm32h743_usart.c ----------------------------------------------------------------------------------------------

// USART1 runs (its clock on, RCC_APB2ENR.USART1EN, and set up) once the console, Uart.Open or Console.Read has started
// it: the runtime's own flag, not RCC_APB2ENR read back, so that what it does depends on nothing but what it wrote
extern volatile u8 stm32_usart_started;
#define STM32_USART_STARTED() (stm32_usart_started != 0)

#endif
