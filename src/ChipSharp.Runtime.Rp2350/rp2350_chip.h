// ChipSharp runtime for the Raspberry Pi RP2350 (its Arm cores): what the runtime's C files share. The registers are
// written by hand, as the RP2040 runtime's are, from Raspberry Pi's RP2350 datasheet (build f6dffdf503a8) and pico-sdk
// 2.2.0's hardware_regs (src/rp2350/hardware_regs/include/hardware/regs/*.h, generated from the same register data as
// the SVD, chips/svd/RP2350.svd); a test checks each literal address here against that SVD. Only the runtime's own
// files include this header; the hardware contract's functions are in rp2350_runtime.c (the clocks at 150 MHz, the
// alarm on TIMER0, the stack's limit, what runs before the program stops), rp2350_pins.c (pins, pulls, the pin event),
// rp2350_uart.c (UART0 and UART1: the console both ways, Uart, the uart event), rp2350_i2c.c, rp2350_spi.c,
// rp2350_adc.c and rp2350_pwm.c, on the ARMv7-M base's (armv7m.h: the start-up, the time's interface, the delays, the
// clock, the timer event, the failures). The facts and their sources are in targets/chip/rp2350.json.
//
// What is the RP2040's and what is not. The peripherals the runtime uses are the RP2040's, register for register: the
// PL011 UARTs, the PL022 SPI controllers, the DW_apb_i2c controllers, the ADC (its AINSEL one bit wider), the PWM slices,
// SIO's GPIO set/clear/xor (at other offsets), IO_BANK0's GPIOn_CTRL and PADS_BANK0's pads (one bit more, ISO), the
// timer (its interrupt registers 8 bytes on), the crystal oscillator and the PLLs; so is the GPIO function table for GPIO
// 0-29 (SPI F1, UART F2, I2C F3, PWM F4, SIO F5: datasheet 9.4, Table 677). What differs, and why this runtime has its
// own copy of the C (rp2040_*.c, adapted): every block's base address (datasheet 2.2, Table 13; the RP2040's are
// 0x4000c000 RESETS, ...), the RESETS bits (UART0 is bit 26, the RP2040's 22), the interrupt numbers (Table 95: UART0 is
// IRQ 33, the RP2040's 20), the clock dividers (16.16 fixed point, CLK_REF_DIV's integer in bits 23-16), the timer's
// tick (the TICKS block, not the watchdog's), the pads' isolation (ISO, set at reset: a pad keeps its reset state until it
// is cleared, datasheet 9.7) and their input enable (IE, clear at reset), IO_BANK0's interrupt registers (six of them, at
// 0x230), and the base the runtime stands on: ARMv8-M Mainline's Cortex-M33 (BASEPRI, the FPU), the ARMv7-M
// base's, where the RP2040's is ARMv6-M's (PRIMASK).
//
// Interrupts. Every one the runtime turns on has the lowest priority (the base's start-up), so none preempts another.
// The runtime's (each enabled in the NVIC only once something uses it):
//
//   0       TIMER0_IRQ_0: alarm 0, the alarm (the end of a delay, the timer event's time), rp2350_runtime.c, which runs
//           the timer event's method (chipsharp_isr_irq52, the base's) when its time has come
//   21      IO_IRQ_BANK0: a watched pin's edge, then the pin event's method, chipsharp_isr_irq53 (rp2350_pins.c)
//   33, 34  UART0_IRQ, UART1_IRQ: bytes received, which the runtime puts in the port's buffer; then, on a watched port, the
//           uart event's method, chipsharp_isr_irq54 (rp2350_uart.c)
//
// The events are numbered past the NVIC's 52 (targets/chip/rp2350.json's "interrupts", as the Blue Pill's are): their
// interrupts are the runtime's, which find out whether the event happened and then call the method's entry, an ordinary
// function.

#ifndef RP2350_CHIP_H
#define RP2350_CHIP_H

#include "armv7m.h"

#define REG ARMV7M_REG

// Every peripheral register has aliases that change only some bits in one write (datasheet 2.1.3, as the RP2040's)
#define ALIAS_XOR 0x1000u
#define ALIAS_SET 0x2000u
#define ALIAS_CLEAR 0x3000u

// ---- The clocks the start-up sets (rp2350_runtime.c) -------------------------------------------------------------

// The board's crystal (the RP2350-Zero's and the Pico 2's: 12 MHz, as the bootrom and pico-sdk assume), clk_ref (the
// crystal: the TICKS block's reference), clk_sys (PLL_SYS: the cores, I2C, PWM) and clk_peri (clk_sys: the UARTs
// and SPI), pico-sdk 2.2.0's defaults for the RP2350 (hardware_clocks/clocks.h: SYS_CLK_HZ 150 MHz, PLL_SYS_VCO_FREQ_HZ
// 1500 MHz, PLL_SYS_POSTDIV1 5, POSTDIV2 2)
#define RP2350_XOSC_HZ 12000000u
#define RP2350_CLK_SYS_HZ 150000000u
#define RP2350_CLK_PERI_HZ RP2350_CLK_SYS_HZ

// ---- RESETS (datasheet 7.5) --------------------------------------------------------------------------------------

#define RESETS_RESET 0x40020000u
#define RESETS_RESET_DONE 0x40020008u
#define RESET_ADC (1u << 0)
#define RESET_I2C0 (1u << 4)
#define RESET_IO_BANK0 (1u << 6)
#define RESET_PADS_BANK0 (1u << 9)
#define RESET_PLL_SYS (1u << 14)
#define RESET_PLL_USB (1u << 15)
#define RESET_PWM (1u << 16)
#define RESET_SPI0 (1u << 18)
#define RESET_TIMER0 (1u << 23)
#define RESET_UART0 (1u << 26)

// Takes blocks out of reset and waits until they are (RESET_DONE).
static inline void rp2350_unreset(u32 blocks)
{
    REG(RESETS_RESET + ALIAS_CLEAR) = blocks;
    while ((REG(RESETS_RESET_DONE) & blocks) != blocks)
    {
    }
}

// Through a reset and out of it again: the block starts afresh.
static inline void rp2350_reset(u32 blocks)
{
    REG(RESETS_RESET + ALIAS_SET) = blocks;
    rp2350_unreset(blocks);
}

// ---- CLOCKS, XOSC, the PLLs, TICKS (datasheet 8.1, 8.2, 8.6, 8.5) --------------------------------------------------

#define CLOCKS_CLK_REF_CTRL 0x40010030u
#define CLOCKS_CLK_REF_DIV 0x40010034u
#define CLOCKS_CLK_REF_SELECTED 0x40010038u
#define CLOCKS_CLK_SYS_CTRL 0x4001003cu
#define CLOCKS_CLK_SYS_DIV 0x40010040u
#define CLOCKS_CLK_SYS_SELECTED 0x40010044u
#define CLOCKS_CLK_PERI_CTRL 0x40010048u
#define CLOCKS_CLK_PERI_DIV 0x4001004cu
#define CLOCKS_CLK_ADC_CTRL 0x4001006cu
#define CLOCKS_CLK_ADC_DIV 0x40010070u
#define CLOCKS_CLK_SYS_RESUS_CTRL 0x40010084u
#define CLK_REF_SRC_XOSC 2u            // CLK_REF_CTRL.SRC: xosc_clksrc
#define CLK_SYS_SRC_AUX 1u             // CLK_SYS_CTRL.SRC: clksrc_clk_sys_aux
#define CLK_SYS_AUXSRC_PLL_SYS (0u << 5)
#define CLK_PERI_AUXSRC_CLK_SYS (0u << 5)
#define CLK_ADC_AUXSRC_PLL_USB (0u << 5)
#define CLK_ENABLE (1u << 11)
// A divider of 1: the integer part's 1, in bits 23-16 of CLK_REF_DIV and 31-16 of the others (the RP2040's: bits 9-8,
// 31-8)
#define CLK_DIV_1 (1u << 16)

#define XOSC_CTRL 0x40048000u
#define XOSC_STATUS 0x40048004u
#define XOSC_STARTUP 0x4004800cu
#define XOSC_FREQ_RANGE_1_15MHZ 0xaa0u
#define XOSC_ENABLE (0xfabu << 12)
#define XOSC_STABLE (1u << 31)
// The crystal's start-up wait, in 256 of its cycles: about 1 ms, times pico-sdk's PICO_XOSC_STARTUP_DELAY_MULTIPLIER, 6
// (hardware_xosc/xosc.c), for a slow crystal
#define XOSC_STARTUP_DELAY (((RP2350_XOSC_HZ / 1000u + 128u) / 256u) * 6u)

#define PLL_SYS_CS 0x40050000u
#define PLL_SYS_PWR 0x40050004u
#define PLL_SYS_FBDIV_INT 0x40050008u
#define PLL_SYS_PRIM 0x4005000cu
#define PLL_USB_CS 0x40058000u
#define PLL_USB_PWR 0x40058004u
#define PLL_USB_FBDIV_INT 0x40058008u
#define PLL_USB_PRIM 0x4005800cu
#define PLL_LOCK (1u << 31)
#define PLL_PWR_PD (1u << 0)
#define PLL_PWR_POSTDIVPD (1u << 3)
#define PLL_PWR_VCOPD (1u << 5)
#define PLL_POSTDIVS(one, two) (((u32)(one) << 16) | ((u32)(two) << 12))

// The tick generators: TIMER0's counts clk_ref's cycles, CYCLES of them a tick, so with 12 of the crystal's 12 MHz TIMER0
// counts microseconds (datasheet 8.5; pico-sdk's tick_start). New on the RP2350, whose watchdog no longer ticks the timer
#define TICKS_TIMER0_CTRL 0x40108018u
#define TICKS_TIMER0_CYCLES 0x4010801cu
#define TICKS_ENABLE 1u

// ---- TIMER0 (datasheet 12.8) ---------------------------------------------------------------------------------------

#define TIMER0_ALARM0 0x400b0010u
#define TIMER0_ARMED 0x400b0020u
#define TIMER0_TIMERAWH 0x400b0024u  // the count's high word, not latched
#define TIMER0_TIMERAWL 0x400b0028u
#define TIMER0_INTR 0x400b003cu
#define TIMER0_INTE 0x400b0040u
#define TIMER_ALARM0_BIT 1u

// TIMER0's microseconds, the low 32 bits (wraps every 71 minutes)
static inline u32 rp2350_timer_low(void)
{
    return REG(TIMER0_TIMERAWL);
}

// ---- The interrupts (datasheet 3.2, Table 95; pico-sdk's intctrl.h) -----------------------------------------------

#define RP2350_IRQ_TIMER0_IRQ_0 0u
#define RP2350_IRQ_IO_IRQ_BANK0 21u
#define RP2350_IRQ_UART0_IRQ 33u
#define RP2350_IRQ_UART1_IRQ 34u

// The entries of the program's [Interrupt] methods the runtime calls, by the numbers of the target's "interrupts" table
// (the timer event's is the base's, CHIPSHARP_ARMV7M_TIMER_EVENT)
#define PIN_EVENT chipsharp_isr_irq53
#define UART_EVENT chipsharp_isr_irq54
void PIN_EVENT(void);
void UART_EVENT(void);

// ---- The pins: IO_BANK0, PADS_BANK0, SIO (datasheet 9.11.1, 9.11.3, 3.1.3) ------------------------------------------

// GPIO 0-29, the RP2350A's (QFN-60); GPIO 30-47 are the RP2350B's alone (QFN-80: datasheet 9.4, Table 677)
#define RP2350_PIN_COUNT 30
#define RP2350_IS_PIN(pin) ((pin) >= 0 && (pin) < RP2350_PIN_COUNT)

#define IO_BANK0_GPIO0_CTRL 0x40028004u
#define IO_BANK0_GPIO_CTRL(pin) (IO_BANK0_GPIO0_CTRL + 8u * (u32)(pin))
#define IO_BANK0_INTR0 0x40028230u
#define IO_BANK0_PROC0_INTE0 0x40028248u
#define IO_BANK0_PROC0_INTS0 0x40028278u
#define FUNCTION_SPI 1u
#define FUNCTION_UART 2u
#define FUNCTION_I2C 3u
#define FUNCTION_PWM 4u
#define FUNCTION_SIO 5u
#define FUNCTION_NONE 0x1fu
#define FUNCTION_MASK 0x1fu

#define PADS_BANK0_GPIO0 0x40038004u
#define PADS_BANK0_GPIO(pin) (PADS_BANK0_GPIO0 + 4u * (u32)(pin))
#define PAD_SCHMITT (1u << 1)
#define PAD_PULL_DOWN (1u << 2)
#define PAD_PULL_UP (1u << 3)
#define PAD_DRIVE_4MA (1u << 4)
#define PAD_INPUT_ENABLE (1u << 6)
#define PAD_OUTPUT_DISABLE (1u << 7)
// Isolation: set at reset (the pad's reset value is 0x116: ISO, 4 mA, the pull-down, the Schmitt trigger, and no input),
// it latches the pad as it was and keeps whatever function the pin has away from it; cleared once the pin is set up, as
// pico-sdk's gpio_set_function does (datasheet 9.7: "Non-SDK applications ported from RP2040 must clear the ISO bit before
// using a GPIO"; 9.11.3, GPIO0.ISO: "Remove this once the pad is configured by software")
#define PAD_ISOLATION (1u << 8)

#define SIO_GPIO_IN 0xd0000004u
#define SIO_GPIO_OUT_SET 0xd0000018u
#define SIO_GPIO_OUT_CLR 0xd0000020u
#define SIO_GPIO_OUT_XOR 0xd0000028u
#define SIO_GPIO_OE_SET 0xd0000038u
#define SIO_GPIO_OE_CLR 0xd0000040u

// A pin given to a function (SIO, a UART, ...), as pico-sdk's gpio_set_function: the pad's input on and its output not
// disabled (its pulls and drive as they are), the function, then the isolation off, so that the pad follows the function
// from the moment it is free.
static inline void rp2350_select_function(chipsharp_i32 pin, u32 function)
{
    u32 pad = REG(PADS_BANK0_GPIO(pin));
    REG(PADS_BANK0_GPIO(pin)) = (pad & ~PAD_OUTPUT_DISABLE) | PAD_INPUT_ENABLE;
    REG(IO_BANK0_GPIO_CTRL(pin)) = function;
    REG(PADS_BANK0_GPIO(pin) + ALIAS_CLEAR) = PAD_ISOLATION;
}

// ---- The peripherals' blocks (datasheet 2.2.4, Table 13) ---------------------------------------------------------

#define UART0_UARTDR 0x40070000u
#define UART1_UARTDR 0x40078000u
#define SPI0_SSPCR0 0x40080000u
#define SPI1_SSPCR0 0x40088000u
#define I2C0_IC_CON 0x40090000u
#define I2C1_IC_CON 0x40098000u
#define ADC_CS 0x400a0000u
#define ADC_RESULT 0x400a0004u
#define PWM_CH0_CSR 0x400a8000u

// UART0 and UART1, SPI0 and SPI1, I2C0 and I2C1: each pair 0x8000 apart (the RP2040's, 0x4000)
#define RP2350_UART_BASE(port) (UART0_UARTDR + 0x8000u * (u32)(port))
#define RP2350_SPI_BASE(bus) (SPI0_SSPCR0 + 0x8000u * (u32)(bus))
#define RP2350_I2C_BASE(bus) (I2C0_IC_CON + 0x8000u * (u32)(bus))

// A failure of the program's use of the hardware (armv7m_console_failures.c): "Unhandled exception. " and text with n0
// to n3 in place of {0} to {3}, as string.Format writes them; the program stops
__attribute__((noreturn)) void chipsharp_hardware_failure(const char *text, int n0, int n1, int n2, int n3);

// ---- In rp2350_uart.c ----------------------------------------------------------------------------------------------

// UART0 runs (out of reset and set up) once the console, Uart.Open or Console.Read has started it: the runtime's own
// flag, not RESETS read back, so that what it does depends on nothing but what it wrote
extern volatile u8 rp2350_uart0_started;

#endif
