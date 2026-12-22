// ChipSharp runtime for the Espressif ESP32: what the runtime's C files share (the chip's registers, how an interrupt is
// routed to the CPU, waiting for one, the few helpers every file uses). Only the runtime's own files include it; the
// hardware contract's functions are in esp32_runtime.c (start-up, the clock switch, pins, delays, clock, registers),
// esp32_interrupts.c (the timer and pin events), esp32_console.c (the console on UART0) and esp32_failures.c.
//
// Interrupts. A peripheral's interrupt is a source of the interrupt matrix (esp32_interrupts.h, ESP-IDF's
// soc/interrupts.h: 0 to 68), whose map register for the PRO CPU (DPORT_PRO_<SOURCE>_MAP, 0x3ff00104 + 4 * source;
// TRM v5, Interrupt Matrix) holds the number of the CPU interrupt it raises. The runtime uses only CPU interrupts that
// are level 1 and level-triggered and not the core's own (core-isa.h XCHAL_INT<n>_LEVEL 1 and _TYPE LEVEL; not the
// timers' 6, 15 and 16, the software ones 7 and 29, the profiling 11), and of those the ones ESP-IDF keeps for nothing
// (esp_hw_support/port/esp32/esp_cpu_intr.c, intr_desc_table: 0, 1, 4, 5 and 8 are Wi-Fi's and Bluetooth's): 2, 3, 9,
// 12, 13, 17, 18; and 8, which that table keeps for Bluetooth's baseband in a build with Bluetooth only, as no program
// built with this runtime has a radio. A source nothing uses is routed to 6, an interrupt of the core's own that the
// matrix cannot raise (ESP-IDF's intr_alloc.c, INT_MUX_DISABLED_INTNO 6). The level-1 interrupt entry and its dispatch
// (xtensa_vectors.S, xtensa_dispatch.c) run chipsharp_isr_irq<n> for each pending CPU interrupt n that INTENABLE has. The
// runtime's interrupts (the target's "interrupts" table, targets/chip/esp32.json, has the events a program's [Interrupt]
// methods handle):
//
//    2  TIMG0's timer 0 alarm (source TG0_T0_LEVEL, 14): the end of a delay                    esp32_runtime.c
//    3  TIMG0's timer 1 alarm (TG0_T1_LEVEL, 15): the timer event, the program's               esp32_interrupts.c
//    7  the pin event, the program's: no source; the core's software interrupt, which nothing    esp32_interrupts.c
//       raises, and whose entry the handler of 9 calls
//    8  GPIO_NMI (23): the select pins' levels, in a program with SpiPeripheral                 espressif_spi_peripheral.c
//    9  GPIO (22): the pins' changes, which the runtime's handler turns into the pin event    esp32_interrupts.c
//   12  UART0 (34): bytes came, which wakes Console.Read                                       esp32_console.c
//   13  UART0-2 (34-36) once Uart.Open has opened them, and FROM_CPU_INTR0 (24) from the first   esp32_uart.c
//       Uart.Watch: bytes into the ports' buffers, which the runtime's handler turns into the
//       uart event
//   17  TWAI (45): a CAN frame came, in a program with Can                                     espressif_twai.c
//   18  the uart event, the program's: no source, never enabled; the handler of 13 calls its     esp32_uart.c
//       entry
//
// The SPI peripheral's event has the number 33, past the core's. The handlers run one at a time (the entry runs them with
// PS.INTLEVEL 1), all at level 1.
//
// Waiting. WAITI 0 lowers PS.INTLEVEL to 0 and stops the core until an interrupt, in one instruction (Xtensa ISA,
// WAITI): with the interrupts masked while the code checks whether what it waits for has come, an interrupt that comes
// after the check is taken by the WAITI itself, so no wait sleeps through the interrupt that ends it.

#ifndef ESP32_CHIP_H
#define ESP32_CHIP_H

#include "chipsharp_hardware.h"
#include "esp32_registers.h"
#include "esp32_interrupts.h"
#include "esp32_pins.h"

// TIMG0's timers count APB's 40 MHz (the crystal, once chipsharp_chip_init has put the CPU on it) over DIVIDER: 8 ticks
// a microsecond
#define ESP32_TIMER_DIVIDER 5u
#define ESP32_TICKS_PER_MICROSECOND 8u

// The CPU interrupts of the runtime (above)
#define ESP32_CPU_DELAY 2u
#define ESP32_CPU_TIMER_EVENT 3u
#define ESP32_CPU_GPIO 9u
#define ESP32_CPU_CONSOLE 12u
#define ESP32_CPU_UART 13u

// The CPU interrupt a source nothing uses is routed to: the core's timer 0, which the matrix cannot raise
#define ESP32_CPU_NONE 6u

// The interrupt matrix's map register of a source for the PRO CPU: DPORT_PRO_MAC_INTR_MAP (source 0) + 4 * source
#define ESP32_MAP(source) (*(volatile uint32_t *)(DPORT_PRO_MAC_INTR_MAP_ADDRESS + 4u * (unsigned int)(source)))

// TIMG0's timer t (0 or 1): its registers, timer 1's 0x24 after timer 0's (TRM v5, Timer Group: TIMGn_TxCONFIG_REG ...)
#define ESP32_TIMER(t, offset) (*(volatile uint32_t *)(TIMG0_T0CONFIG_ADDRESS + 0x24u * (unsigned int)(t) + (offset)))
#define ESP32_TIMER_CONFIG 0x00u
#define ESP32_TIMER_LO 0x04u
#define ESP32_TIMER_HI 0x08u
#define ESP32_TIMER_UPDATE 0x0cu
#define ESP32_TIMER_ALARM_LO 0x10u
#define ESP32_TIMER_ALARM_HI 0x14u
#define ESP32_TIMER_LOAD_LO 0x18u
#define ESP32_TIMER_LOAD_HI 0x1cu
#define ESP32_TIMER_LOAD 0x20u

// The pins' GPIO registers by bank: GPIO 0-31 are bit n of GPIO_OUT, GPIO_ENABLE, GPIO_IN, GPIO_STATUS; GPIO 32-39 bit
// n - 32 of GPIO_OUT1, GPIO_ENABLE1, GPIO_IN1, GPIO_STATUS1
#define ESP32_BANK(pin) ((unsigned int)(pin) >> 5)
#define ESP32_BIT(pin) (1u << ((unsigned int)(pin) & 31u))
#define ESP32_GPIO_OUT(bank) (*(volatile uint32_t *)(GPIO_OUT_ADDRESS + 0x0cu * (bank)))
#define ESP32_GPIO_OUT_SET(bank) (*(volatile uint32_t *)(GPIO_OUT_W1TS_ADDRESS + 0x0cu * (bank)))
#define ESP32_GPIO_OUT_CLEAR(bank) (*(volatile uint32_t *)(GPIO_OUT_W1TC_ADDRESS + 0x0cu * (bank)))
#define ESP32_GPIO_ENABLE_SET(bank) (*(volatile uint32_t *)(GPIO_ENABLE_W1TS_ADDRESS + 0x0cu * (bank)))
#define ESP32_GPIO_ENABLE_CLEAR(bank) (*(volatile uint32_t *)(GPIO_ENABLE_W1TC_ADDRESS + 0x0cu * (bank)))
#define ESP32_GPIO_IN(bank) (*(volatile uint32_t *)(GPIO_IN_ADDRESS + 4u * (bank)))
#define ESP32_GPIO_STATUS_CLEAR(bank) (*(volatile uint32_t *)(GPIO_STATUS_W1TC_ADDRESS + 0x0cu * (bank)))
#define ESP32_GPIO_PRO_INTERRUPTS(bank) (*(volatile uint32_t *)(GPIO_PCPU_INT_ADDRESS + 0x14u * (bank)))

// A pin's own registers by GPIO number: its configuration (GPIO_PINn: the interrupt type and enable) and its output's
// selection in the GPIO matrix (GPIO_FUNCn_OUT_SEL_CFG), each pin's 4 bytes after the one before
#define ESP32_GPIO_PIN(pin) (*(volatile uint32_t *)(GPIO_PIN0_ADDRESS + 4u * (unsigned int)(pin)))
#define ESP32_GPIO_OUT_SEL(pin) (*(volatile uint32_t *)(GPIO_FUNC0_OUT_SEL_CFG_ADDRESS + 4u * (unsigned int)(pin)))

// GPIO_FUNCn_OUT_SEL_CFG's OUT_SEL of the simple GPIO output: bit n of GPIO_OUT, driven where GPIO_ENABLE's bit n is set
// (ESP-IDF's gpio_ll_matrix_out_default, SIG_GPIO_OUT_IDX)
#define ESP32_SIMPLE_GPIO_OUTPUT 256u

// The pads by GPIO number (esp32_runtime.c has the table and where each fact comes from). A pad's IO_MUX register is
// not in GPIO order: iomux is its offset from IO_MUX's base, 0 for a GPIO the chip does not have. A pad that is an RTC
// GPIO too (0, 2, 4, 12-15, 25-27, 32-39) has its RTC side in an RTCIO register, rtc its offset from RTCIO's base (0
// for none): mux its MUX_SEL bit (set, the pad is the RTC's; clear, the IO_MUX's), pull its pull-up's bit (RUE), the
// pull-down's (RDE) the one above, 0 for none (GPIO 34-39 have no pulls). On those pads the pulls are the RTCIO's alone:
// IO_MUX's FUN_WPU and FUN_WPD do nothing there (ESP32 errata GPIO-3.6).
struct esp32_pad
{
    unsigned char iomux;
    unsigned char rtc;
    unsigned char mux;
    unsigned char pull;
};

#define ESP32_PIN_LIMIT 40
#define ESP32_FIRST_INPUT_ONLY 34 // GPIO 34-39 have no output driver (soc_caps.h SOC_GPIO_VALID_OUTPUT_GPIO_MASK)

#define ESP32_IO_MUX(offset) (*(volatile uint32_t *)(IO_MUX_PIN_CTRL_ADDRESS + (offset)))
#define ESP32_RTCIO(offset) (*(volatile uint32_t *)(RTC_IO_OUT_ADDRESS + (offset)))

// IO_MUX's function 2 is the GPIO (TRM v5, IO_MUX Pad List: "Function 2"; ESP-IDF's PIN_FUNC_GPIO 2)
#define ESP32_IO_MUX_GPIO 2u

// esp32_runtime.c: the pad of a GPIO, or 0 for a number no pin has
const struct esp32_pad *chipsharp_esp32_pad(chipsharp_i32 pin);

// esp32_runtime.c: the pad's input on, the pad given to the IO_MUX (an RTC pad's MUX_SEL cleared) and the IO_MUX
// function the GPIO
void chipsharp_esp32_pad_input(const struct esp32_pad *pad);

// The level-1 interrupts masked (PS.INTLEVEL raised to XCHAL_EXCM_LEVEL, 3), returning PS as it was, and back.
static inline unsigned int esp32_interrupts_off(void)
{
    unsigned int ps;
    __asm__ volatile("rsil %0, 3" : "=r"(ps) : : "memory");
    return ps;
}

static inline void esp32_interrupts_back(unsigned int ps)
{
    __asm__ volatile("wsr %0, PS\n\trsync" : : "r"(ps) : "memory");
}

// True when the level-1 interrupts can come (PS.INTLEVEL 0: the program's own code once chipsharp_chip_init is done)
static inline int esp32_interrupts_on(void)
{
    unsigned int ps;
    __asm__ volatile("rsr %0, PS" : "=r"(ps));
    return (ps & 0xfu) == 0;
}

// Sleeps until an interrupt, unless *woken is set: the check with the interrupts masked, then WAITI 0, which unmasks
// them and waits in one instruction (above). Only with the interrupts on (esp32_interrupts_on), or nothing wakes it.
static inline void esp32_sleep(volatile unsigned int *woken)
{
    unsigned int ps = esp32_interrupts_off();
    if (*woken == 0)
    {
        __asm__ volatile("waiti 0" : : : "memory");
    }

    esp32_interrupts_back(ps);
}

// Routes an interrupt source to a CPU interrupt (ESP32_CPU_NONE: to none).
static inline void esp32_route(unsigned int source, unsigned int cpu)
{
    ESP32_MAP(source) = cpu;
}

// A CPU interrupt on or off in INTENABLE (a read and a write of the core's register, so with the interrupts masked).
static inline void esp32_cpu_interrupt(unsigned int cpu, int on)
{
    unsigned int ps = esp32_interrupts_off();
    unsigned int enabled;
    __asm__ volatile("rsr %0, INTENABLE" : "=r"(enabled));
    enabled = on ? enabled | (1u << cpu) : enabled & ~(1u << cpu);
    __asm__ volatile("wsr %0, INTENABLE\n\trsync" : : "r"(enabled) : "memory");
    esp32_interrupts_back(ps);
}

// esp32_runtime.c: the handler of CPU interrupt 9, the GPIO's (esp32_interrupts.c sets it)
extern void (*chipsharp_esp32_gpio_handler)(void);

// esp32_console.c: where Console.Read takes UART0's bytes from once Uart.Open(0, ...) has taken its input into port 0's
// buffer (esp32_uart.c sets it); null until then
extern unsigned int (*chipsharp_esp32_console_input)(void);

// esp32_uart.c: a port's next received byte, or -1, and how many wait, as the receive interrupt has brought them, for the
// console (not what is still in the FIFO, which Uart.ReadByte and Available take too). A program that does not receive with
// Uart has no others, and these under Uart's names (chipsharp_uart_console.h says why).
#if __has_include("chipsharp_uart_console.h")
#define chipsharp_esp32_uart_received ChipSharp_Runtime_UartReadByte
#define chipsharp_esp32_uart_waiting ChipSharp_Runtime_UartAvailable
#endif
chipsharp_i32 chipsharp_esp32_uart_received(chipsharp_i32 port);
chipsharp_i32 chipsharp_esp32_uart_waiting(chipsharp_i32 port);

// esp32_runtime.c: the count of TIMG0's timer t, 8 ticks a microsecond, all 64 bits (timer 0 counts from start-up)
unsigned long long chipsharp_esp32_count(unsigned int timer);

// esp32_runtime.c: TIMG0's timer t's alarm at target, which comes even when the count passed target before the alarm
// was set (then 2 microseconds from now, or more)
void chipsharp_esp32_alarm(unsigned int timer, unsigned long long target);

#endif
