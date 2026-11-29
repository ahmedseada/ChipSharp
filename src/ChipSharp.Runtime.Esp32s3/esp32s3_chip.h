// ChipSharp runtime for the Espressif ESP32-S3: what the runtime's C files share (the chip's registers, how an interrupt
// is routed to core 0, the few helpers every file uses), and the chip's half of the shared Espressif layer (espressif.h,
// src/ChipSharp.Runtime.Espressif: its pins, SYSTIMER's time and events, the USB console and the failures are the
// layer's, written once for the C5 and the S3; this header has what is the S3's in them). Only the runtime's own files
// and the layer's include it; the hardware contract's functions are in the layer's files, esp32s3_uart.c (UART0, the
// console's second port) and the Xtensa runtime's.
//
// What the S3's blocks share with the C5's, register by register (the two SVDs, chips/svd/esp32s3.svd and esp32c5.svd,
// compared field by field): SYSTIMER is the same (every register at the same offset with the same fields; the C5 adds
// CONF's ETM_EN); the USB Serial/JTAG controller is the same (EP1, EP1_CONF, INT_RAW/ST/ENA/CLR's SERIAL_IN_EMPTY and
// SERIAL_OUT_RECV_PKT; the C5 adds four line-coding interrupts and later registers); the GPIO block and the IO MUX have
// the same registers and fields by name (GPIO_OUT and its W1TS and W1TC, GPIO_ENABLE, GPIO_IN, GPIO_STATUS,
// GPIO_PINn's INT_TYPE, INT_ENA and PAD_DRIVER, GPIO_FUNCn_OUT_SEL_CFG, IO_MUX_GPIOn's MCU_SEL, FUN_IE, FUN_WPU,
// FUN_WPD) at other offsets: the S3 has a second bank (GPIO_OUT1 and friends, GPIO 32-48), its CPU interrupt status is
// GPIO_PCPU_INT (the C5's GPIO_PROCPU_INT), and its GPIO_FUNCn_IN_SEL_CFG's matrix bit is SEL, bit 7 (the C5's
// SIG_IN_SEL, bit 8). The UART is not the same (the C5's has CONF0_SYNC, CLKDIV_SYNC and REG_UPDATE and its clock in
// PCR; the S3's its clock in UART_CLK_CONF, and wider FIFO counts), nor are the clock and reset registers (the S3's
// SYSTEM_PERIP_CLK_EN0 and _RST_EN0, the C5's PCR).
//
// Interrupts. A peripheral's interrupt is a source of the interrupt matrix (esp32s3_interrupts.h, ESP-IDF's
// soc/interrupts.h: 99 sources), whose map register for core 0 (INTERRUPT_CORE0, base 0x600c2000 + 4 * source) holds
// the number of the core's interrupt it raises, 0 to 31 (TRM, Interrupt Matrix; ESP-IDF's intr_matrix_set). The core's
// own interrupts take nothing from the matrix (6, 7, 11, 15, 16, 29: its timers, software and profiling interrupts), so
// a source mapped to one raises nothing (the map registers' reset value is 16, 0x10 in the SVD): the runtime maps every
// source it does not use to 6, the core's timer 0, as ESP-IDF does (intr_alloc.c INT_MUX_DISABLED_INTNO, and the ESP32's
// runtime). The core takes an interrupt that is pending (INTERRUPT), enabled (INTENABLE) and
// above PS.INTLEVEL; the level-1 ones come to the Xtensa runtime's level-1 entry and dispatch (xtensa_vectors.S,
// xtensa_dispatch.c), which runs chipsharp_isr_irq<n>. The runtime uses only level-1 interrupts that are external and
// level-triggered (core-isa.h's XCHAL_INTLEVEL1_MASK 0x000637ff, ESP-IDF's esp_cpu_intr.c: 0-5, 8, 9, 12, 13, 17, 18
// are level 1 and level-triggered, 10 is edge-triggered, 6 and 7 internal), and of them those ESP-IDF does not keep for
// the radio (0 the Wi-Fi MAC's, 4 the baseband's): the source stays high until the handler clears it. Its interrupts
// (the target's "interrupts" table, targets/chip/esp32s3.json, has the two events'):
//
//   1  alarm 0 of SYSTIMER (source SYSTIMER_TARGET0, 57): the end of a delay           espressif_runtime.c
//   2  alarm 1 (SYSTIMER_TARGET1, 58): the timer event                                 espressif_events.c
//   3  GPIO (16): the pin event                                                        espressif_events.c
//   8  UART0 (27): a byte came on the console's second port, which wakes Console.Read  esp32s3_uart.c
//   9  USB Serial/JTAG (96): a packet came from the host, which wakes Console.Read     espressif_usb_console.c
//
// (5, 12, 13, 17 and 18 are left for the peripherals to come: a Uart's event and receive buffer.) SYSTIMER's interrupts
// are level interrupts on the S3 (soc_caps.h SOC_SYSTIMER_INT_LEVEL 1; soc/interrupts.h still names them ..._EDGE_...).
// The handlers run one at a time (the level-1 entry runs them at PS.INTLEVEL 1), all at the same level.

#ifndef ESP32S3_CHIP_H
#define ESP32S3_CHIP_H

#include "chipsharp_hardware.h"
#include "esp32s3_registers.h"
#include "esp32s3_interrupts.h"
#include "esp32s3_pins.h"

// ---- The shared layer's data (espressif.h says what each is) -----------------------------------------------------

// GPIO 0-21 and 26-48 (soc_caps.h SOC_GPIO_VALID_GPIO_MASK: "0~48 valid except 22~25"), GPIO 0-31 in GPIO_OUT and its
// friends, 32-48 in GPIO_OUT1 and theirs
#define ESP_PIN_COUNT 49
#define ESP_GPIO_BANKS 2

static inline int esp_is_pin(int pin)
{
    return (pin >= 0 && pin <= 21) || (pin >= 26 && pin < ESP_PIN_COUNT);
}

// The pins whose edge interrupt asks the CPU: GPIO_PCPU_INT (GPIO 0-31) and GPIO_PCPU_INT1 (32-48), for both cores
// (ESP-IDF's gpio_ll.h for the S3: "pcpu_int register represents GPIO0-31 interrupt status on both cores")
#define ESP_GPIO_CPU_INT GPIO_PCPU_INT
#define ESP_GPIO_CPU_INT1 GPIO_PCPU_INT1

// IO MUX function 1 is the GPIO matrix on every pin (ESP-IDF's io_mux_reg.h for the S3: PIN_FUNC_GPIO 1);
// GPIO_FUNCn_IN_SEL_CFG's SEL (bit 7) takes an input signal from the matrix
#define ESP_IO_MUX_GPIO 1u
#define ESP_IN_SEL_MATRIX 0x80u

// SYSTIMER's ticks: 16 a microsecond (CNT_CLK, the 40 MHz crystal over 2.5 on average: the TRM's System Timer, "Clock
// Source Selection"; ESP-IDF's systimer_ticks_to_us for the S3, ticks / 16)
#define ESP_TICKS_PER_MICROSECOND 16u

// The interrupt sources the shared layer routes, and the core's interrupts they go to (above)
#define ESP_SOURCE_SYSTIMER_TARGET0 ESP32S3_IRQ_SYSTIMER_TARGET0
#define ESP_SOURCE_SYSTIMER_TARGET1 ESP32S3_IRQ_SYSTIMER_TARGET1
#define ESP_SOURCE_GPIO ESP32S3_IRQ_GPIO
#define ESP_SOURCE_USB_SERIAL_JTAG ESP32S3_IRQ_USB_DEVICE
#define ESP_LINE_DELAY 1
#define ESP_LINE_TIMER_EVENT 2
#define ESP_LINE_PIN_EVENT 3
#define ESP_LINE_USB_RECEIVE 9

// The console is on UART0 too (esp32s3_uart.c): the devkit's "UART" port, ESP-IDF's console on the S3 by default
#define ESP_CONSOLE_UART 1

// The S3's own: UART0's interrupt for the console, and the interrupt that takes nothing (a core's internal one)
#define S3_LINE_UART0 8
#define S3_LINE_NONE 6u

// The interrupt matrix's map register of a source for core 0: base + 4 * source (ESP-IDF's interrupt_core0_reg.h; the
// SVD's first, the Wi-Fi MAC's, is at the base)
#define S3_MAP(source) (*(volatile uint32_t *)(INTERRUPT_CORE0_PRO_MAC_INTR_MAP_ADDRESS + 4u * (unsigned int)(source)))

// ---- The shared layer's helpers: interrupts on the Xtensa core --------------------------------------------------

// The level-1 interrupts masked (PS.INTLEVEL raised to XCHAL_EXCM_LEVEL, 3, as the heap's lock does), returning PS as it
// was; and PS back. Every interrupt the runtime uses is level 1.
static inline unsigned int esp_interrupts_off(void)
{
    unsigned int ps;
    __asm__ volatile("rsil %0, 3" : "=r"(ps) : : "memory");
    return ps;
}

static inline void esp_interrupts_back(unsigned int ps)
{
    __asm__ volatile("wsr %0, PS\n\trsync" : : "r"(ps) : "memory");
}

static inline int esp_interrupts_are_on(void)
{
    unsigned int ps;
    __asm__ volatile("rsr %0, PS" : "=r"(ps));
    return (ps & 0xfu) == 0;
}

// Interrupts on, for good: PS.INTLEVEL 0 (the reset handler left it at 15), chipsharp_chip_init's last step.
static inline void esp_interrupts_start(void)
{
    unsigned int ps;
    __asm__ volatile("rsil %0, 0" : "=r"(ps) : : "memory");
    (void)ps;
}

// Routes an interrupt source to the core's interrupt line (S3_LINE_NONE: none).
static inline void esp_route(unsigned int source, unsigned int line)
{
    S3_MAP(source) = line;
}

// The core takes interrupt line from now on: its bit of INTENABLE, which is read and written with interrupts masked.
static inline void esp_enable(unsigned int line)
{
    unsigned int ps = esp_interrupts_off();
    unsigned int enabled;
    __asm__ volatile("rsr %0, INTENABLE" : "=r"(enabled));
    enabled |= 1u << line;
    __asm__ volatile("wsr %0, INTENABLE\n\trsync" : : "r"(enabled) : "memory");
    esp_interrupts_back(ps);
}

// Nothing the ROM (or ESP-IDF's bootloader) left may interrupt before the runtime says so: every source mapped to the
// interrupt that takes nothing; no interrupt of the core enabled (the reset handler has
// cleared INTENABLE already), none of its edge-triggered or software ones pending (INTCLEAR).
static inline void esp_quiet_interrupts(void)
{
    for (unsigned int source = 0; source < ESP32S3_IRQ_COUNT; source++)
    {
        S3_MAP(source) = S3_LINE_NONE;
    }

    __asm__ volatile("wsr %0, INTENABLE\n\twsr %1, INTCLEAR\n\trsync" : : "r"(0u), "r"(0xffffffffu) : "memory");
}

// SYSTIMER's clock on and out of reset (SYSTEM_PERIP_CLK_EN0's SYSTIMER_CLK_EN, set from reset, and PERIP_RST_EN0's
// SYSTIMER_RST, clear from reset: ESP-IDF's systimer_ll_enable_bus_clock and _reset_register for the S3). Its counter's
// clock is the crystal's: there is nothing else to choose.
static inline void esp_systimer_clock_on(void)
{
    SYSTEM_PERIP_CLK_EN0 |= SYSTEM_PERIP_CLK_EN0_SYSTIMER_CLK_EN_MASK;
    SYSTEM_PERIP_RST_EN0 &= ~SYSTEM_PERIP_RST_EN0_SYSTIMER_RST_MASK;
}

// Waiting for an interrupt without the race of "check, then sleep": the level-1 interrupts are masked while the flag is
// checked, and WAITI 0 lowers PS.INTLEVEL to 0 and waits in one instruction (the Xtensa ISA's WAITI: an interrupt that
// came between the check and WAITI is taken as WAITI lowers the level, and the core does not sleep). The handler that
// ends the wait sets the flag; the interrupt returns after WAITI, and PS is put back as it was. Interrupts must be on
// (PS.INTLEVEL 0), or nothing wakes the core; with them off the caller polls instead.
static inline void esp_sleep(volatile unsigned int *woken)
{
    unsigned int ps = esp_interrupts_off();
    if (*woken == 0)
    {
        __asm__ volatile("waiti 0" : : : "memory");
    }

    esp_interrupts_back(ps);
}

static inline void esp_wake(volatile unsigned int *woken)
{
    *woken = 1;
}

#endif
