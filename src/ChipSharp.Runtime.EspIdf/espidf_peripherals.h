// ChipSharp runtime of an ESP-IDF build on the ESP32-S3 (the runtime "espidf-xtensa"): what its peripherals' files share
// (espidf_uart.c, espidf_i2c.c, espidf_spi.c: UART1 and UART2, I2C and SPI in a program that uses Wifi, Wi-Fi wave 2's
// piece E1). Each is the freestanding S3's file (esp32s3_serial.c, espressif_i2c.c, espressif_spi.c) with the same
// behaviour, pins, speeds and messages, its registers reached through ESP-IDF's headers (the LL layer, hal/*_ll.h, and the
// register structures, soc/*_struct.h), not ESP-IDF's drivers:
//
//   - a program's [Interrupt] handler may call Uart, I2c and Spi (their functions are calls, not waits:
//     src/ChipSharp.Abstractions/HardwareContract.cs), and so may code with Interrupts.Off; ESP-IDF's drivers wait for
//     FreeRTOS's semaphores and queues on their transfers (ESP-IDF v6.1.1: esp_driver_uart/src/uart.c, tx_mux taken by
//     uart_write_bytes's uart_tx_all at line 1733, uart_tx_chars at 1717, uart_wait_tx_done at 1652;
//     esp_driver_i2c/i2c_master.c, bus_lock_mux taken by s_i2c_synchronous_transaction at line 1019, cmd_semphr by
//     s_i2c_send_commands at 539; esp_driver_spi/src/gpspi/spi_master.c, spi_device_queue_trans's xQueueSend at line
//     1236, spi_device_polling_start's spi_bus_lock_acquire_start at 1391), which neither may do;
//   - the uart event runs the program's handler once the bytes are in the port's buffer: ESP-IDF's UART driver keeps its
//     own interrupt handler and ring buffer, with no hook for it;
//   - the freestanding API allocates nothing; the drivers take their state from ESP-IDF's heap (uart.c's
//     uart_driver_install, i2c_master.c line 1062, spi_master.c line 297).
//
// What ESP-IDF owns stays ESP-IDF's: the clock and reset bits of the peripherals, which share SYSTEM_PERIP_CLK_EN0/1 and
// SYSTEM_PERIP_RST_EN0/1 with the drivers on core 0, change only under ESP-IDF's lock (PERIPH_RCC_ATOMIC,
// esp_hw_support/include/esp_private/periph_ctrl.h: the LL's *_enable_bus_clock and *_reset_register refuse to compile
// outside it); an interrupt is ESP-IDF's esp_intr_alloc, called from the program's task, so on its core (core 1: "the
// interrupt is allocated on the core that calls", esp_hw_support/intr_alloc.c, esp_intr_alloc_intrstatus's
// esp_cpu_get_core_id), and its handler runs the program's handler on the program's stack as the timer's and the pin's
// do (espidf_xtensa.c's run_event). The GPIO matrix's registers are written as the freestanding build writes them, one
// register per pin and signal.
//
// The ESP32-S3's first (its registers, its GPIO matrix signals, its texts); since Wi-Fi wave 2's piece E2b the classic
// ESP32's too, and the pulse counters (espidf_pulse_counter.c) and bit streams (espidf_bitstream.c) of both: what differs
// on the ESP32 is under CONFIG_IDF_TARGET_ESP32 below and in each file, the S3's lines as they were. On the ESP32 (the
// freestanding esp32 runtime's esp32_bus.h and esp32_chip.h, whose rules these follow): its pins are GPIO 0-19, 21-23,
// 25-27 and 32-39, GPIO 34-39 inputs only (soc_caps.h SOC_GPIO_VALID_OUTPUT_GPIO_MASK); a pad that is an RTC GPIO too is
// the IO MUX's only while its RTCIO MUX_SEL is clear, and takes its pulls in RTCIO (ESP32 errata GPIO-3.6), as
// espidf_xtensa.c's set_pull and select_gpio do; and its UARTs, I2C and SPI controllers and RMT count the APB, which
// ESP-IDF runs at 80 MHz with the CPU at 160 MHz (soc/esp32/include/soc/soc.h APB_CLK_FREQ; the freestanding runtime runs
// it at the crystal's 40 MHz), not the crystal.
//
// Since Wi-Fi wave 2's piece D2, the RISC-V chips' too (the runtime "espidf-riscv": the ESP32-C3, C6 and C5,
// espidf_riscv.c), under CONFIG_IDF_TARGET_ARCH_RISCV below and in each file, the S3's and the ESP32's lines as they were.
// On them (the freestanding esp32c3, esp32c6 and esp32c5 runtimes' chip headers, esp32c3_chip.h and the rest, whose texts
// and rules these follow): one core, which the program shares with ESP-IDF's Wi-Fi, so an interrupt is allocated on it
// whoever asks, and "held off" is mstatus.MIE (espidf_riscv.c's interrupts_off, the same); every pin can drive; the GPIO
// matrix's input select is a field of another width on each (in_sel and sig_in_sel: the C3's bit 6, the C6's 7, the C5's
// 8), so it is written through ESP-IDF's gpio_ll rather than as a number; the crystal is 40 MHz on the C3 and the C6 and
// 48 MHz on the C5 (soc_caps.h SOC_XTAL_SUPPORT_40M, SOC_XTAL_SUPPORT_48M), and the peripherals count it.

#ifndef ESPIDF_PERIPHERALS_H
#define ESPIDF_PERIPHERALS_H

#include <stdint.h>
#include "sdkconfig.h"
#include "soc/io_mux_reg.h"
#include "hal/gpio_ll.h"
#include "hal/gpio_types.h"
#include "chipsharp_espidf.h"

#if !CONFIG_IDF_TARGET_ESP32S3 && !CONFIG_IDF_TARGET_ESP32 && !CONFIG_IDF_TARGET_ARCH_RISCV
#error "espidf_peripherals.h: the peripherals of an ESP-IDF build are the ESP32-S3's and the ESP32's (Wi-Fi wave 2, E1 and E2b)"
#endif

#if CONFIG_IDF_TARGET_ESP32
#include "soc/soc.h"
#include "hal/rtc_io_ll.h"
#endif

#if __has_include("esp_timer.h")
#include "esp_timer.h"
#else
// esp_timer's count of microseconds since boot, callable from an interrupt (components/esp_timer/include/esp_timer.h): in
// every ESP-IDF app, its header on the include path only of a component that requires esp_timer (espidf_xtensa.c, the same)
int64_t esp_timer_get_time(void);
#endif

#if CONFIG_IDF_TARGET_ESP32
// How the messages name the ESP32, its pins and those that can drive (the freestanding esp32 runtime's texts:
// esp32_pulse_counter.h, esp32_uart.c, esp32_spi.c)
#define ESPIDF_CHIP_NAME "ESP32"
#define ESPIDF_PINS_TEXT "GPIO 0-19, 21-23, 25-27 and 32-39"
#define ESPIDF_OUTPUTS_TEXT "GPIO 0-19, 21-23, 25-27, 32 and 33"

// The APB's clock under ESP-IDF, the ESP32's UARTs', I2C controllers', SPI controllers' and RMT's: 80 MHz with the CPU on
// the PLL (soc/esp32/include/soc/soc.h APB_CLK_FREQ; the TRM v5, 3.2.3: APB_CLK is 80 MHz whenever the CPU runs from the
// PLL; ESP-IDF changes it only with power management, CONFIG_PM_ENABLE, which the runtime's sdkconfig leaves off)
#define ESPIDF_APB_HZ ((unsigned int)APB_CLK_FREQ)
#elif CONFIG_IDF_TARGET_ESP32S3
// How the messages name the chip and its pins (the freestanding S3's esp32s3_chip.h: ESP_CHIP_NAME, ESP_PINS_TEXT)
#define ESPIDF_CHIP_NAME "ESP32-S3"
#define ESPIDF_PINS_TEXT "GPIO0 to GPIO21 and GPIO26 to GPIO48"
#elif CONFIG_IDF_TARGET_ESP32C3
// The RISC-V chips (D2): how the messages name each and its pins, the freestanding runtimes' ESP_CHIP_NAME and
// ESP_PINS_TEXT (esp32c3_chip.h, esp32c6_chip.h, esp32c5_chip.h)
#define ESPIDF_CHIP_NAME "ESP32-C3"
#define ESPIDF_PINS_TEXT "GPIO0 to GPIO21"
#elif CONFIG_IDF_TARGET_ESP32C6
#define ESPIDF_CHIP_NAME "ESP32-C6"
#define ESPIDF_PINS_TEXT "GPIO0 to GPIO30"
#elif CONFIG_IDF_TARGET_ESP32C5
#define ESPIDF_CHIP_NAME "ESP32-C5"
#define ESPIDF_PINS_TEXT "GPIO0 to GPIO28"
#endif

#if CONFIG_IDF_TARGET_ESP32C5
// The C5's 48 MHz crystal, its peripherals' clock (soc_caps.h SOC_XTAL_SUPPORT_48M; the freestanding esp32c5_chip.h's
// C5_XTAL_HZ), so a bus's speed is the freestanding build's (D2)
#define ESPIDF_XTAL_HZ 48000000u
#else
// The 40 MHz crystal, the clock of the three (the chip takes no other: soc_caps.h SOC_XTAL_SUPPORT_40M), so a bus's speed
// does not depend on APB (80 MHz under ESP-IDF at 160 MHz) or the CPU's clock, and is the freestanding build's
#define ESPIDF_XTAL_HZ 40000000u
#endif

// The time limits are kept in ticks of 1/16 microsecond, as the freestanding S3 keeps them in SYSTIMER's (esp32s3_chip.h:
// 16 a microsecond), from esp_timer's microseconds
#define ESPIDF_TICKS_PER_MICROSECOND 16u

static inline unsigned long long espidf_ticks(void)
{
    return (unsigned long long)esp_timer_get_time() * ESPIDF_TICKS_PER_MICROSECOND;
}

#if CONFIG_IDF_TARGET_ARCH_RISCV
// mstatus.MIE cleared: every interrupt of the one core held off, around what a handler must not see half done
// (espidf_riscv.c's interrupts_off, the same); returns MIE as it was (8 on, 0 off), which espidf_interrupts_back takes
static inline unsigned int espidf_interrupts_off(void)
{
    unsigned int status;
    __asm__ volatile("csrrci %0, mstatus, 8" : "=r"(status) : : "memory");
    return status & 8u;
}

static inline void espidf_interrupts_back(unsigned int was)
{
    if (was != 0)
    {
        __asm__ volatile("csrsi mstatus, 8" : : : "memory");
    }
}
#else
// PS.INTLEVEL raised to 3 (XCHAL_EXCM_LEVEL, core-isa.h): this core's level-1 to level-3 interrupts held off, around what a
// handler on this core must not see half done (espidf_xtensa.c's interrupts_off, the same); PS back as it was
static inline unsigned int espidf_interrupts_off(void)
{
    unsigned int ps;
    __asm__ volatile("rsil %0, 3" : "=r"(ps) : : "memory");
    return ps;
}

static inline void espidf_interrupts_back(unsigned int ps)
{
    __asm__ volatile("wsr %0, PS\n\trsync" : : "r"(ps) : "memory");
}
#endif

#if CONFIG_IDF_TARGET_ESP32
// GPIO 0-19, 21-23, 25-27 and 32-39: soc_caps.h's SOC_GPIO_VALID_GPIO_MASK (through hal/gpio_types.h GPIO_IS_VALID_GPIO)
// without GPIO 20, which only the ESP32-PICO-V3's package has, as the freestanding esp32 runtime's pads leave it out
// (esp32_runtime.c's table, chipsharp_esp32_pad)
static inline int espidf_is_pin(int pin)
{
    return GPIO_IS_VALID_GPIO(pin) && pin != 20;
}

// A pin with an output driver: GPIO 34-39 have none (soc_caps.h SOC_GPIO_VALID_OUTPUT_GPIO_MASK; esp32_bus.h's
// esp32_output_pin)
static inline int espidf_is_output_pin(int pin)
{
    return GPIO_IS_VALID_OUTPUT_GPIO(pin) && pin != 20;
}
#else
// GPIO 0-21 and 26-48 (hal/gpio_types.h GPIO_IS_VALID_GPIO with soc_caps.h's SOC_GPIO_PIN_COUNT 49 and
// SOC_GPIO_VALID_GPIO_MASK, "0~48 valid except 22~25": the freestanding S3's esp_is_pin)
static inline int espidf_is_pin(int pin)
{
    return GPIO_IS_VALID_GPIO(pin);
}

// Every pin of the S3 drives (soc_caps.h SOC_GPIO_VALID_OUTPUT_GPIO_MASK is SOC_GPIO_VALID_GPIO_MASK)
static inline int espidf_is_output_pin(int pin)
{
    return GPIO_IS_VALID_GPIO(pin);
}
#endif

#if CONFIG_IDF_TARGET_ESP32
// The pad becomes the GPIO matrix's (IO MUX function PIN_FUNC_GPIO), its input on and its pull-down off; its pull-up on
// with pull_up, else off. An RTC pad is given to the IO MUX first (RTCIO's MUX_SEL cleared: rtcio_ll_function_select's
// RTCIO_LL_FUNC_DIGITAL) and its pulls are RTCIO's (RUE, RDE: errata GPIO-3.6; rtc_io_num_map, hal/rtc_io_periph.h, the
// pad's RTC GPIO number or -1; GPIO 34-39 have no pulls, which rtcio_ll leaves alone), as esp32_bus.h's esp32_select
// writes them; any other pad's are the IO MUX's FUN_WPU and FUN_WPD
static inline void espidf_pad(int pin, int pull_up)
{
    int rtc = rtc_io_num_map[pin];
    if (rtc >= 0)
    {
        rtcio_ll_function_select(rtc, RTCIO_LL_FUNC_DIGITAL);
        rtcio_ll_pulldown_disable(rtc);
        if (pull_up)
        {
            rtcio_ll_pullup_enable(rtc);
        }
        else
        {
            rtcio_ll_pullup_disable(rtc);
        }
    }

    gpio_ll_func_sel(&GPIO, (uint8_t)pin, PIN_FUNC_GPIO);
    gpio_ll_input_enable(&GPIO, (uint32_t)pin);
    gpio_ll_pulldown_dis(&GPIO, (uint32_t)pin);
    if (pull_up && rtc < 0)
    {
        gpio_ll_pullup_en(&GPIO, (uint32_t)pin);
    }
    else
    {
        gpio_ll_pullup_dis(&GPIO, (uint32_t)pin);
    }
}
#else
// The pad becomes the GPIO matrix's (IO MUX function PIN_FUNC_GPIO), its input on and its pull-down off; its pull-up on
// with pull_up, else off (the freestanding layer's esp_pad, espressif.h)
static inline void espidf_pad(int pin, int pull_up)
{
    gpio_ll_func_sel(&GPIO, (uint8_t)pin, PIN_FUNC_GPIO);
    gpio_ll_input_enable(&GPIO, (uint32_t)pin);
    gpio_ll_pulldown_dis(&GPIO, (uint32_t)pin);
    if (pull_up)
    {
        gpio_ll_pullup_en(&GPIO, (uint32_t)pin);
    }
    else
    {
        gpio_ll_pullup_dis(&GPIO, (uint32_t)pin);
    }
}
#endif

// The pin's driver open-drain or push-pull (GPIO_PINn's PAD_DRIVER: hal/gpio_ll.h gpio_ll_od_enable)
static inline void espidf_open_drain(int pin, int on)
{
    if (on)
    {
        gpio_ll_od_enable(&GPIO, (uint32_t)pin);
    }
    else
    {
        gpio_ll_od_disable(&GPIO, (uint32_t)pin);
    }
}

// The pin drives the peripheral's output signal: GPIO_FUNCn_OUT_SEL_CFG holds it, OEN_SEL 0 (the peripheral says when the
// pin is driven), as the freestanding layer's esp_connect_output writes it (soc/gpio_struct.h: func_sel bits 0-8)
static inline void espidf_connect_output(int pin, unsigned int signal)
{
    GPIO.func_out_sel_cfg[pin].val = signal;
}

#if CONFIG_IDF_TARGET_ARCH_RISCV
// The peripheral's input signal reads the pin: GPIO_FUNCn_IN_SEL_CFG's pin first, then SIG_IN_SEL (the matrix's), with
// interrupts off between, through gpio_ll (its field is bit 6, 7 or 8 on the three: the freestanding runtimes'
// ESP_IN_SEL_MATRIX 0x40, 0x80, 0x100)
static inline void espidf_connect_input(int pin, unsigned int signal)
{
    unsigned int was = espidf_interrupts_off();
    gpio_ll_set_input_signal_matrix_source(&GPIO, signal, (uint32_t)pin, false);
    gpio_ll_set_input_signal_from(&GPIO, signal, true);
    espidf_interrupts_back(was);
}
#else
// GPIO_FUNCn_IN_SEL_CFG's SIG_IN_SEL (bit 7): the input signal comes through the GPIO matrix (soc/gpio_struct.h,
// func_in_sel_cfg's sig_in_sel; the freestanding S3's ESP_IN_SEL_MATRIX)
#define ESPIDF_IN_SEL_MATRIX 0x80u

// The peripheral's input signal reads the pin, as the freestanding layer's esp_connect_input writes it
static inline void espidf_connect_input(int pin, unsigned int signal)
{
    GPIO.func_in_sel_cfg[signal].val = (uint32_t)pin | ESPIDF_IN_SEL_MATRIX;
}
#endif

// ---- What espidf_xtensa.c gives the peripherals' files (espidf_riscv.c on the RISC-V chips) --------------------------

// Runs an event's entry (the program's chipsharp_isr_irq<n>) from an interrupt's handler on the program's task's stack,
// as the timer's and the pin's run
void chipsharp_espidf_run_event(void (*entry)(void));

// Uart.Open(0, ...) has taken UART0, the console's: the console's own receive interrupt freed (the port's interrupt fills
// the program's buffer now), and Console.Read reads take's bytes
void chipsharp_espidf_console_uart0_taken(chipsharp_i32 (*take)(void));

// From UART0's interrupt once the program has the port: bytes came, and the program's task, waiting in Console.Read, wakes
void chipsharp_espidf_console_received(void);

// Set by a peripheral's file that allocates interrupts of the program's events (espidf_uart.c's uart event): what turns
// them off when the program fails (chipsharp_halt_failure), with the timer's and the pin's
extern void (*chipsharp_espidf_events_off)(void);

#endif
