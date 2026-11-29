// ChipSharp runtime for the Espressif ESP32-C5: what the runtime's C files share (the chip's registers, how an interrupt
// is routed to the CPU, the few helpers every file uses), and the chip's half of the shared Espressif layer (espressif.h,
// src/ChipSharp.Runtime.Espressif: its pins, SYSTIMER's time and events, the USB console and the failures are the
// layer's, written once for the C5 and the S3; this header has what is the C5's in them). Only the runtime's own files
// include it; the hardware contract's functions are in the layer's files and esp32c5_runtime.c (waiting for an
// interrupt), esp32c5_uart.c (UART0 and the uart event), esp32c5_i2c.c, esp32c5_spi.c, esp32c5_adc.c, esp32c5_pwm.c.
//
// Interrupts. A peripheral's interrupt is a source of the interrupt matrix (esp32c5_interrupts.h, ESP-IDF's
// soc/interrupts.h), whose map register (base + 4 * source) holds the CLIC interrupt id of a CPU line to raise: 16 to
// 47 for the 32 lines (0 is none; TRM 11.5.3). The CLIC (TRM 2.8.2, ESP-IDF's soc/clic_reg.h) then takes the id when it
// is enabled (its IE byte), above the threshold, and interrupts are on (mstatus.MIE); the handler is the trap entry's
// dispatch (riscv32_vectors.c): chipsharp_isr_irq<id>. Every id the runtime uses is level-triggered and not vectored (as
// the CLIC resets them): the line stays high until the handler clears the source. The runtime's ids (these are the
// target's "interrupts" table, targets/chip/esp32c5.json, for the three events a program's [Interrupt] methods handle):
//
//   16  alarm 0 of SYSTIMER (source SYSTIMER_TARGET0, 61): the end of a delay           espressif_runtime.c
//   17  alarm 1 (SYSTIMER_TARGET1, 62): the timer event                                 espressif_events.c
//   18  GPIO (31): the pin event                                                        espressif_events.c
//   19  the uart event: UART0 (47) while a program watches it, and the software interrupt FROM_CPU_INTR0 (23)
//       that runs it for bytes that were already there                                   esp32c5_uart.c
//   20  UART0 (47) while nothing watches it: the runtime's handler fills the receive buffer   esp32c5_uart.c
//   21  USB Serial/JTAG (54): a packet came from the host, which wakes Console.Read     espressif_usb_console.c
//
// The handlers run one at a time (the trap turns MIE off, MRET turns it back on), all at the same level.

#ifndef ESP32C5_CHIP_H
#define ESP32C5_CHIP_H

#include "chipsharp_hardware.h"
#include "esp32c5_registers.h"
#include "esp32c5_interrupts.h"
#include "esp32c5_pins.h"

// ---- The shared layer's data (espressif.h says what each is) -----------------------------------------------------

// The pins GPIO0 to GPIO28, in GPIO_OUT and its friends (one bank)
#define ESP_PIN_COUNT 29
#define ESP_GPIO_BANKS 1

static inline int esp_is_pin(int pin)
{
    return pin >= 0 && pin < ESP_PIN_COUNT;
}

// The pins whose edge interrupt asks the CPU (GPIO_PROCPU_INT; the C5 has one CPU)
#define ESP_GPIO_CPU_INT GPIO_PROCPU_INT

// IO MUX function 1 is the GPIO matrix on every pin (ESP-IDF's PIN_FUNC_GPIO); GPIO_FUNCn_IN_SEL_CFG's SIG_IN_SEL (bit 8)
// takes an input signal from the matrix
#define ESP_IO_MUX_GPIO 1u
#define ESP_IN_SEL_MATRIX 0x100u

// SYSTIMER's ticks: 16 a microsecond (CNT_CLK, the crystal over 3; TRM 14.1)
#define ESP_TICKS_PER_MICROSECOND 16u

// The interrupt sources the shared layer routes, and the CLIC ids they go to (above)
#define ESP_SOURCE_SYSTIMER_TARGET0 ESP32C5_IRQ_SYSTIMER_TARGET0
#define ESP_SOURCE_SYSTIMER_TARGET1 ESP32C5_IRQ_SYSTIMER_TARGET1
#define ESP_SOURCE_GPIO ESP32C5_IRQ_GPIO
#define ESP_SOURCE_USB_SERIAL_JTAG ESP32C5_IRQ_USB_SERIAL_JTAG
#define ESP_LINE_DELAY 16
#define ESP_LINE_TIMER_EVENT 17
#define ESP_LINE_PIN_EVENT 18
#define ESP_LINE_USB_RECEIVE 21

// The console is the USB Serial/JTAG port alone: UART0 is the program's (esp32c5_uart.c), so a program has both
#define ESP_CONSOLE_UART 0

// The C5's own ids (esp32c5_uart.c)
#define C5_ID_UART_EVENT 19u
#define C5_ID_UART_RECEIVE 20u

// The CLIC: one word of four bytes per interrupt id at 0x20801000 + 4 * id: pending (IP, bit 0), enable (IE, bit 0),
// attributes (SHV bit 0, TRIG bits 2-1, MODE bits 7-6) and control (CTL: the level and priority); mintthresh (CSR 0x347)
// is the level an interrupt must be above.
#define C5_CLIC_BASE 0x20800000u
#define C5_CLIC_BYTE(id, byte) (*(volatile unsigned char *)(C5_CLIC_BASE + 0x1000u + 4u * (unsigned int)(id) + (byte)))
#define C5_CLIC_IE 1u
#define C5_CLIC_ATTR 2u
#define C5_CLIC_LEVEL_MACHINE 0xc0u // MODE 3 (machine), TRIG 0 (level, positive), SHV 0 (not vectored)

// The interrupt matrix's map register of a source: base + 4 * source (ESP-IDF's interrupt_matrix_reg.h; the SVD leaves
// out the maps of sources 42 and 43, so its names from MSPI on are off: INTERRUPT_CORE0_INTR_MAP0 is the base)
#define C5_MAP(source) (*(volatile uint32_t *)(INTERRUPT_CORE0_INTR_MAP0_ADDRESS + 4u * (unsigned int)(source)))

// ---- The shared layer's helpers: interrupts on the RISC-V core and its CLIC ---------------------------------------

// Interrupts off, returning whether they were on (mstatus.MIE, bit 3), and back as they were.
static inline unsigned int esp_interrupts_off(void)
{
    unsigned int mstatus;
    __asm__ volatile("csrrci %0, mstatus, 8" : "=r"(mstatus) : : "memory");
    return mstatus & 8u;
}

static inline void esp_interrupts_back(unsigned int enabled)
{
    if (enabled != 0)
    {
        __asm__ volatile("csrsi mstatus, 8" : : : "memory");
    }
}

static inline int esp_interrupts_are_on(void)
{
    unsigned int mstatus;
    __asm__ volatile("csrr %0, mstatus" : "=r"(mstatus));
    return (mstatus & 8u) != 0;
}

// Interrupts on, for good: chipsharp_chip_init's last step.
static inline void esp_interrupts_start(void)
{
    __asm__ volatile("csrsi mstatus, 8" : : : "memory");
}

// Routes an interrupt source to the CPU line of CLIC id (0: none), and enables the id (level-triggered, not vectored).
static inline void esp_route(unsigned int source, unsigned int id)
{
    C5_MAP(source) = id;
}

static inline void esp_enable(unsigned int id)
{
    C5_CLIC_BYTE(id, C5_CLIC_ATTR) = C5_CLIC_LEVEL_MACHINE;
    C5_CLIC_BYTE(id, C5_CLIC_IE) = 1;
}

// Nothing the ROM left may interrupt before the runtime says so: no source routed, no CLIC interrupt enabled, the
// threshold at the lowest level (every level is above it), the CLINT's timer and software interrupts left off.
static inline void esp_quiet_interrupts(void)
{
    for (unsigned int source = 0; source < ESP32C5_IRQ_COUNT + 1u; source++)
    {
        C5_MAP(source) = 0;
    }

    for (unsigned int id = 16; id < 48; id++)
    {
        C5_CLIC_BYTE(id, C5_CLIC_IE) = 0;
    }

    __asm__ volatile("csrw 0x347, zero" : : : "memory"); // mintthresh
}

// SYSTIMER's bus and function clocks on (the function clock is the crystal over 3, 16 MHz).
static inline void esp_systimer_clock_on(void)
{
    PCR_SYSTIMER_CONF |= PCR_SYSTIMER_CONF_SYSTIMER_CLK_EN_MASK;
    PCR_SYSTIMER_FUNC_CLK_CONF = (PCR_SYSTIMER_FUNC_CLK_CONF & ~PCR_SYSTIMER_FUNC_CLK_CONF_SYSTIMER_FUNC_CLK_SEL_MASK)
        | PCR_SYSTIMER_FUNC_CLK_CONF_SYSTIMER_FUNC_CLK_EN_MASK;
}

// esp32c5_runtime.c: waiting for an interrupt without the race of "check, then wfi" (the interrupt comes in between and
// the core sleeps for one that may never come). chipsharp_c5_sleep returns at once when *woken is not 0, else sleeps
// (wfi) until an interrupt. A handler that ends the wait calls chipsharp_c5_wake on the same flag: it sets it, and when
// it interrupted chipsharp_c5_sleep before its wfi, makes the core start it again (mepc back to its check), which then
// sees the flag. Interrupts must be on, or nothing wakes the core (the simulator and the chip alike); with them off the
// caller polls instead.
void chipsharp_c5_sleep(volatile unsigned int *woken);
void chipsharp_c5_wake(volatile unsigned int *woken);
#define esp_sleep chipsharp_c5_sleep
#define esp_wake chipsharp_c5_wake

#endif
