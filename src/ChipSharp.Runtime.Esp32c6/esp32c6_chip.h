// ChipSharp runtime for the Espressif ESP32-C6: what the runtime's C files share (the chip's registers, how an interrupt
// is routed to the CPU, the few helpers every file uses), and the chip's half of the shared Espressif layer (espressif.h,
// src/ChipSharp.Runtime.Espressif: its pins, SYSTIMER's time and events, the USB console, the failures, I2C, SPI and PWM
// are the layer's, written once for the C5, the S3 and the C6; this header has what is the C6's in them). Only the
// runtime's own files include it; the hardware contract's functions are in the layer's files and esp32c6_runtime.c
// (waiting for an interrupt), esp32c6_uart.c (UART0 and the uart event), esp32c6_adc.c (the ADC).
//
// Interrupts. A peripheral's interrupt is a source of the interrupt matrix (esp32c6_interrupts.h, ESP-IDF's
// soc/interrupts.h), whose map register (base + 4 * source) holds the CPU interrupt line to raise, 1 to 31 (0 is none;
// hal/interrupt_plic_ll.h). PLIC_MX (ESP-IDF's soc/plic_reg.h; not the C5's CLIC) then takes the line when it is enabled,
// its priority is at least the threshold, its bit of mie is set (the core's own mask: the ROM's esprv_intc_int_enable
// sets it with PLIC_MX's, below) and interrupts are on (mstatus.MIE); the core jumps to the vector table's
// entry for the line (mtvec in vectored mode: riscv32_vectored.S, each entry the one trap entry) and the trap entry's
// dispatch (riscv32_vectors.c) runs chipsharp_isr_irq<line>, mcause's number. Every line the runtime uses is
// level-triggered, priority 1 over a threshold of 1 (ESP-IDF's RVHAL_INTR_ENABLE_THRESH): the line stays high until the
// handler clears the source. Lines 3, 4 and 7 are the core's CLINT and 6 is never raised (esp_cpu_intr.c), so the
// runtime's lines are 16 to 21, the very numbers the C5's CLIC ids have. They are the target's "interrupts" table
// (targets/chip/esp32c6.json) for the three events a program's [Interrupt] methods handle:
//
//   16  alarm 0 of SYSTIMER (source SYSTIMER_TARGET0, 57): the end of a delay           espressif_runtime.c
//   17  alarm 1 (SYSTIMER_TARGET1, 58): the timer event                                 espressif_events.c
//   18  GPIO (30): the pin event                                                        espressif_events.c
//   19  the uart event: UART0 (43) while a program watches it, and the software interrupt FROM_CPU_INTR0 (22)
//       that runs it for bytes that were already there                                   esp32c6_uart.c
//   20  UART0 (43) while nothing watches it: the runtime's handler fills the receive buffer   esp32c6_uart.c
//   21  USB Serial/JTAG (USB_DEVICE, 48): a packet came from the host, which wakes Console.Read   espressif_usb_console.c
//   23  TWAI0 and TWAI1 (46, 47): Can, in a program that uses it alone (espressif_twai.c with esp32c6_twai.h)
//
// The handlers run one at a time (the trap turns MIE off, MRET turns it back on), all at the same priority.

#ifndef ESP32C6_CHIP_H
#define ESP32C6_CHIP_H

#include "chipsharp_hardware.h"
#include "esp32c6_registers.h"
#include "esp32c6_interrupts.h"
#include "esp32c6_pins.h"

// ---- The shared layer's data (espressif.h says what each is) -----------------------------------------------------

// The pins GPIO0 to GPIO30, in GPIO_OUT and its friends (one bank; SOC_GPIO_PIN_COUNT 31)
#define ESP_PIN_COUNT 31
#define ESP_GPIO_BANKS 1

static inline int esp_is_pin(int pin)
{
    return pin >= 0 && pin < ESP_PIN_COUNT;
}

// The pins whose edge interrupt asks the CPU (the C6's GPIO_PCPU_INT, the C5's GPIO_PROCPU_INT)
#define ESP_GPIO_CPU_INT GPIO_PCPU_INT

// IO MUX function 1 is the GPIO matrix on every pin (io_mux_reg.h PIN_FUNC_GPIO); GPIO_FUNCn_IN_SEL_CFG's SEL (bit 7:
// gpio_struct.h sig_in_sel, after the 6-bit IN_SEL and IN_INV_SEL) takes an input signal from the matrix; the simple
// GPIO output is signal 128 (gpio_sig_map.h SIG_GPIO_OUT_IDX: the C3's layout, not the C5's and S3's 256)
#define ESP_IO_MUX_GPIO 1u
#define ESP_IN_SEL_MATRIX 0x80u
#define ESP_SIMPLE_GPIO_OUTPUT 128u

// SYSTIMER's ticks: 16 a microsecond (the 40 MHz crystal over 2.5; esp_hw_support's port/esp32c6/systimer.c)
#define ESP_TICKS_PER_MICROSECOND 16u

// The interrupt sources the shared layer routes, and the lines they go to (above)
#define ESP_SOURCE_SYSTIMER_TARGET0 ESP32C6_IRQ_SYSTIMER_TARGET0
#define ESP_SOURCE_SYSTIMER_TARGET1 ESP32C6_IRQ_SYSTIMER_TARGET1
#define ESP_SOURCE_GPIO ESP32C6_IRQ_GPIO
#define ESP_SOURCE_USB_SERIAL_JTAG ESP32C6_IRQ_USB_DEVICE
#define ESP_LINE_DELAY 16
#define ESP_LINE_TIMER_EVENT 17
#define ESP_LINE_PIN_EVENT 18
#define ESP_LINE_USB_RECEIVE 21

// The console is the USB Serial/JTAG port alone: UART0 is the program's (esp32c6_uart.c), so a program has both
#define ESP_CONSOLE_UART 0

// The C6's own lines (esp32c6_uart.c)
#define C6_LINE_UART_EVENT 19u
#define C6_LINE_UART_RECEIVE 20u

// PLIC_MX: a line's priority (1, the lowest that interrupts) and the threshold it must reach (ESP-IDF's
// RVHAL_INTR_ENABLE_THRESH); the lines the runtime may use (16 to 21)
#define C6_PRIORITY 1u
#define C6_THRESHOLD 1u
#define C6_FIRST_LINE 16u
#define C6_LAST_LINE 21u

// The interrupt matrix's map register of a source: base + 4 * source (hal/interrupt_plic_ll.h; source 0's register is
// WIFI_MAC_INTR_MAP)
#define C6_MAP(source) (*(volatile uint32_t *)(INTERRUPT_CORE0_WIFI_MAC_INTR_MAP_ADDRESS + 4u * (unsigned int)(source)))

// ---- The shared layer's helpers: interrupts on the RISC-V core and PLIC_MX -----------------------------------------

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

// Routes an interrupt source to a CPU line (0: none).
static inline void esp_route(unsigned int source, unsigned int line)
{
    C6_MAP(source) = line;
}

// The CPU takes the line: level-triggered, priority 1, enabled in PLIC_MX and in mie, the core's own mask, bit n for
// line n. The ROM's esprv_intc_int_enable (esp32c6.rom.ld: 0x40000720, which ESP-IDF's PLIC chips call) sets both:
// PLIC_MX_INT_ENABLE |= mask, then csrrs mie, mask; and the ROM clears mie as it boots (csrw mie, zero), so a line that
// is only enabled in PLIC_MX never interrupts. PLIC_MX's enable register is shared by every line, so interrupts are off
// around its read and write.
static inline void esp_enable(unsigned int line)
{
    unsigned int enabled = esp_interrupts_off();
    PLIC_MX_INT_TYPE &= ~(1u << line);
    *(volatile uint32_t *)(PLIC_MX_INT_PRI0_ADDRESS + 4u * line) = C6_PRIORITY;
    PLIC_MX_INT_ENABLE |= 1u << line;
    __asm__ volatile("csrs mie, %0" : : "r"(1u << line) : "memory");
    esp_interrupts_back(enabled);
}

// Nothing the ROM left may interrupt before the runtime says so: no source routed, no line enabled (in PLIC_MX nor in
// mie), every line's priority 0, the lines level-triggered and their edges cleared, the threshold 1, so that a line of
// priority 1 or more interrupts once enabled.
static inline void esp_quiet_interrupts(void)
{
    for (unsigned int source = 0; source < INTERRUPT_SOURCES; source++)
    {
        C6_MAP(source) = 0;
    }

    __asm__ volatile("csrw mie, zero" : : : "memory");
    for (unsigned int line = 0; line < CPU_INTERRUPT_LINES; line++)
    {
        *(volatile uint32_t *)(PLIC_MX_INT_PRI0_ADDRESS + 4u * line) = 0;
    }

    PLIC_MX_INT_ENABLE = 0;
    PLIC_MX_INT_TYPE = 0;
    PLIC_MX_INT_CLEAR = 0xffffffffu;
    PLIC_MX_INT_CLEAR = 0;
    PLIC_MX_INT_THRESH = C6_THRESHOLD;
}

// SYSTIMER's bus and function clocks on (the function clock is the crystal, SYSTIMER_FUNC_CLK_SEL 0: XTAL).
static inline void esp_systimer_clock_on(void)
{
    PCR_SYSTIMER_CONF |= PCR_SYSTIMER_CONF_SYSTIMER_CLK_EN_MASK;
    PCR_SYSTIMER_FUNC_CLK_CONF = (PCR_SYSTIMER_FUNC_CLK_CONF & ~PCR_SYSTIMER_FUNC_CLK_CONF_SYSTIMER_FUNC_CLK_SEL_MASK)
        | PCR_SYSTIMER_FUNC_CLK_CONF_SYSTIMER_FUNC_CLK_EN_MASK;
}

// ---- The shared layer's buses and PWM outputs (espressif_i2c.c, espressif_spi.c, espressif_pwm.c) ------------------

// How the messages name the chip and its pins
#define ESP_CHIP_NAME "ESP32-C6"
#define ESP_PINS_TEXT "GPIO0 to GPIO30"

// The crystal's speed in hertz: 40 MHz, the one crystal the C6 takes (soc_caps.h SOC_XTAL_SUPPORT_40M; PCR_SYSCLK_CONF's
// CLK_XTAL_FREQ says 40). The clock sources of I2C, SPI, LEDC, UART0 and the ADC are the crystal, so a bus's speed does
// not depend on the CPU's clock or the PLL.
static inline unsigned int c6_xtal_hz(void)
{
    return 40000000u;
}

// I2C: one controller for programs, I2C0 (the other, LP_I2C, is the low-power core's), its GPIO matrix signals
// I2CEXT0_SCL 45 and I2CEXT0_SDA 46 (gpio_sig_map.h); CTR's SDA_FORCE_OUT and SCL_FORCE_OUT 0 for open-drain pins (the
// SVD: "0: open drain output"); the bus is not cleared after a time-out
#define ESP_I2C_BUSES 1
#define ESP_I2C_BASE(bus) I2C0_SCL_LOW_PERIOD_ADDRESS
#define ESP_I2C_SIGNAL_SCL(bus) 45u
#define ESP_I2C_SIGNAL_SDA(bus) 46u
#define ESP_I2C_OPEN_DRAIN 0u
#define ESP_I2C_CLEAR_BUS 0
#define ESP_I2C_BUSES_TEXT "bus 0 (I2C0)"
#define ESP_I2C_NAME(n) "I2C0"
#define ESP_I2C_NUMBER(n) "0"
#define esp_i2c_source_hz c6_xtal_hz

// The controller's register clock on, through a reset (PCR_I2C0_CONF; ESP-IDF's i2c_ll_enable_bus_clock and
// i2c_ll_reset_register), and its function clock the crystal over div_num + 1 (PCR_I2C_SCLK_CONF, SCLK_SEL 0: XTAL)
static inline void esp_i2c_reset(int bus)
{
    (void)bus;
    PCR_I2C0_CONF = PCR_I2C0_CONF_I2C0_CLK_EN_MASK | PCR_I2C0_CONF_I2C0_RST_EN_MASK;
    PCR_I2C0_CONF = PCR_I2C0_CONF_I2C0_CLK_EN_MASK;
}

static inline void esp_i2c_divider(int bus, unsigned int div_num)
{
    (void)bus;
    PCR_I2C_SCLK_CONF = PCR_I2C_SCLK_CONF_I2C_SCLK_DIV_NUM(div_num) | PCR_I2C_SCLK_CONF_I2C_SCLK_EN_MASK;
}

// SPI: GP-SPI2 (0x60081000), bus 0, its GPIO matrix signals FSPICLK 63, FSPIQ 64 (MISO), FSPID 65 (MOSI) (gpio_sig_map.h).
// The crystal over pre * n: 20 MHz at most (pre 1, n 2), 39062 Hz at least (pre 16, n 64)
#define ESP_SPI_BUSES 1
#define ESP_SPI_BASE(bus) SPI2_CMD_ADDRESS
#define ESP_SPI_SIGNAL_SCK(bus) 63u
#define ESP_SPI_SIGNAL_MISO(bus) 64u
#define ESP_SPI_SIGNAL_MOSI(bus) 65u
#define ESP_SPI_FREQUENCY_MAX 20000000u
#define ESP_SPI_FREQUENCIES_TEXT "from 39062 to 20000000 Hz with the 40 MHz crystal"
#define ESP_SPI_BUSES_TEXT "bus 0 (SPI2, the general-purpose one)"
#define ESP_SPI_NAME(n) "SPI2"
#define ESP_SPI_CONTROLLER(bus) 0
#define ESP_SPI_BUS_NAME(n) "SPI0"
#define ESP_SPI_NUMBER(n) "0"
#define esp_spi_source_hz c6_xtal_hz

// The controller's clocks (ESP-IDF's spi_ll_enable_bus_clock, spi_ll_reset_register, spi_ll_set_clk_source and
// spi_ll_enable_clock for the C6): the register bus, a reset, the crystal as the source (SPI2_CLKM_SEL 0); the C6's PCR
// has no pre-divider for it
static inline void esp_spi_clock(int bus)
{
    (void)bus;
    PCR_SPI2_CONF = PCR_SPI2_CONF_SPI2_CLK_EN_MASK | PCR_SPI2_CONF_SPI2_RST_EN_MASK;
    PCR_SPI2_CONF = PCR_SPI2_CONF_SPI2_CLK_EN_MASK;
    PCR_SPI2_CLKM_CONF = PCR_SPI2_CLKM_CONF_SPI2_CLKM_SEL(0) | PCR_SPI2_CLKM_CONF_SPI2_CLKM_EN_MASK;
}

// The LEDC (0x60007000): 6 channels, their GPIO matrix signals LEDC_LS_SIG_OUT0-5, 0 to 5; a timer's resolution up to
// 20 bits (SOC_LEDC_TIMER_BIT_WIDTH), its CONF's fields (DUTY_RES 0-4, CLK_DIV 5-22, PAUSE 23, RST 24, PARA_UP 26: the
// C5's bits, named without its TIMER_); the 40 MHz crystal makes 1 Hz (over the divider's most, 1024, and 2^20, 0.04 Hz)
// to 1 MHz (at 5 bits, a divider of 1.25)
#define ESP_LEDC_CHANNELS 6
#define ESP_LEDC_CHANNELS_TEXT "6"
#define ESP_LEDC_SIGNAL0 0u
#define ESP_LEDC_MAX_RESOLUTION 20u
#define ESP_LEDC_FREQUENCY_MIN 1
#define ESP_LEDC_FREQUENCY_MAX 1000000
#define ESP_LEDC_FREQUENCIES_TEXT "1 Hz to 1000000 Hz"
#define ESP_LEDC_TIMER_DUTY_RES_POS LEDC_TIMER0_CONF_DUTY_RES_POS
#define ESP_LEDC_TIMER_CLK_DIV_POS LEDC_TIMER0_CONF_CLK_DIV_POS
#define ESP_LEDC_TIMER_PAUSE LEDC_TIMER0_CONF_PAUSE_MASK
#define ESP_LEDC_TIMER_RST LEDC_TIMER0_CONF_RST_MASK
#define ESP_LEDC_TIMER_PARA_UP LEDC_TIMER0_CONF_PARA_UP_MASK
#define ESP_LEDC_SIG_OUT_EN LEDC_CH0_CONF0_SIG_OUT_EN_MASK
#define ESP_LEDC_IDLE_LV LEDC_CH0_CONF0_IDLE_LV_MASK
#define ESP_LEDC_PARA_UP LEDC_CH0_CONF0_PARA_UP_MASK
#define ESP_LEDC_DUTY_START LEDC_CH0_CONF1_DUTY_START_MASK
#define esp_ledc_source_hz c6_xtal_hz

// The LEDC's clocks: the register clock and a reset, the function clock the crystal (PCR_LEDC_SCLK_CONF's SCLK_SEL 3:
// XTAL on the C6, where 0 is no clock; ledc_ll_set_slow_clk_sel), the register clock gate kept open (LEDC_CONF's
// CLK_EN), so that a setting takes effect without a read first. The C6 has no memory block to power (ledc_ll.h:
// "No LEDC memory block on C6").
static inline void esp_ledc_start(void)
{
    PCR_LEDC_CONF = PCR_LEDC_CONF_LEDC_CLK_EN_MASK | PCR_LEDC_CONF_LEDC_RST_EN_MASK;
    PCR_LEDC_CONF = PCR_LEDC_CONF_LEDC_CLK_EN_MASK;
    PCR_LEDC_SCLK_CONF = PCR_LEDC_SCLK_CONF_LEDC_SCLK_SEL(3) | PCR_LEDC_SCLK_CONF_LEDC_SCLK_EN_MASK;
    LEDC_CONF = LEDC_CONF_CLK_EN_MASK;
}

// A short wait, without a timer (the LEDC's gamma RAM is written before SYSTIMER may be read from here): about 5 us at
// the CPU's 40 MHz, longer at a faster clock.
static inline void c6_wait_5us(void)
{
    for (volatile unsigned int i = 0; i < 50u; i++)
    {
    }
}

// A duty's fade of one step that changes nothing, the C6's way (ledc_ll_set_fade_param_range and
// ledc_ll_set_range_number): the channel's gamma RAM is written through its GAMMA_WR register and the address it goes to,
// GAMMA_WR_ADDR (written before and after, with 5 us between, ESP-IDF's workaround of the RAM's clock domain sync: "On
// ESP32C6/H2, gamma ram read/write has the APB and LEDC clock domain sync issue"), one range (DUTY_INC 1 bit 0,
// DUTY_CYCLE 1 bits 1-10, SCALE 0 bits 11-20, DUTY_NUM 1 bits 21-30), then GAMMA_CONF's ENTRY_NUM 1
static inline void esp_ledc_one_step(int channel)
{
    volatile uint32_t *write = (volatile uint32_t *)(LEDC_CH0_GAMMA_WR_ADDRESS + 16u * (unsigned int)channel);
    volatile uint32_t *address = (volatile uint32_t *)(LEDC_CH0_GAMMA_WR_ADDR_ADDRESS + 16u * (unsigned int)channel);
    *address = 0;
    c6_wait_5us();
    *write = 1u | (1u << 1) | (1u << 21);
    *address = 0;
    c6_wait_5us();
    *(volatile uint32_t *)(LEDC_CH0_GAMMA_CONF_ADDRESS + 4u * (unsigned int)channel) = 1u;
}

// esp32c6_runtime.c: waiting for an interrupt without the race of "check, then wfi" (the interrupt comes in between and
// the core sleeps for one that may never come). chipsharp_c6_sleep returns at once when *woken is not 0, else sleeps
// (wfi) until an interrupt. A handler that ends the wait calls chipsharp_c6_wake on the same flag: it sets it, and when
// it interrupted chipsharp_c6_sleep before its wfi, makes the core start it again (mepc back to its check), which then
// sees the flag. Interrupts must be on, or nothing wakes the core; with them off the caller polls instead.
void chipsharp_c6_sleep(volatile unsigned int *woken);
void chipsharp_c6_wake(volatile unsigned int *woken);
#define esp_sleep chipsharp_c6_sleep
#define esp_wake chipsharp_c6_wake

// Pulse counters (espressif_pulse_counter.h, which espressif_pwm.c compiles where this is defined): the PCNT's 4 units
// (TRM v1.2, chapter 31; 0x60012000), unit u's channel 0 the GPIO matrix's signal PCNT_SIG_CH0_IN<u>, 101 + 4u
// (gpio_sig_map.h), the matrix's constant low input 0x3c (ESP-IDF's GPIO_MATRIX_CONST_ZERO_INPUT), its clock and reset
// PCR_PCNT_CONF's CLK_EN and RST_EN (ESP-IDF's pcnt_ll_enable_bus_clock and pcnt_ll_reset_register for the C6)
#define ESP_PCNT_UNITS 4
#define ESP_PCNT_SIGNAL0 101u
#define ESP_PCNT_INPUT_LOW 0x3cu

static inline void esp_pcnt_clock(void)
{
    PCR_PCNT_CONF = PCR_PCNT_CONF_PCNT_CLK_EN_MASK | PCR_PCNT_CONF_PCNT_RST_EN_MASK;
    PCR_PCNT_CONF = PCR_PCNT_CONF_PCNT_CLK_EN_MASK;
}

// Bit streams (espressif_bitstream.h, which espressif_pwm.c compiles where this is defined): the RMT's 2 TX channels, 0
// and 1 (ESP-IDF v6.1.1's esp_hal_rmt/esp32c6/include/hal/rmt_ll.h, RMT_LL_TX_CANDIDATES_PER_INST 2: the C3's RMT, whose
// TRM v1.4 chapter 33 this follows; the C6's TRM chapter was not read), at 0x60006000 (soc/esp32c6 reg_base.h
// DR_REG_RMT_BASE), channel 0's CH0_TX_CONF0 at 0x60006010 (the SVD); channel n's output the GPIO matrix's signal
// RMT_SIG_OUT0_IDX + n, 71 and 72 (gpio_sig_map.h); the RAM at 0x60006400 (ld/esp32c6.peripherals.ld RMTMEM), 4 blocks of
// 48 words (soc_caps.h SOC_RMT_MEM_WORDS_PER_CHANNEL 48), the TX channels' the first 2. Its clocks are PCR's, not
// RMT_SYS_CONF's (rmt_ll.h): PCR_RMT_CONF's CLK_EN and its reset RST_EN (rmt_ll_enable_bus_clock, rmt_ll_reset_register);
// PCR_RMT_SCLK_CONF's SCLK_SEL 3, the crystal (rmt_ll_set_group_clock_src for the C6: 1 PLL_F80M, 2 RC_FAST, 3 XTAL; it
// resets to the PLL's 80 MHz over 2), undivided (DIV_NUM 0, DIV_A 0, DIV_B 1), SCLK_EN: 40 MHz, 25 ns a tick. The RAM's
// power is RMT_SYS_CONF's, as on the S3 and the C3 (rmt_ll_mem_power_by_pmu), powered after reset
#define ESP_RMT_TX_CHANNELS 2
#define ESP_RMT_TX_CHANNELS_TEXT "2"
#define ESP_RMT_SIGNAL0 71u
#define ESP_RMT_TX_CONF0_ADDRESS RMT_CH0_TX_CONF0_ADDRESS
#define ESP_RMT_RAM 0x60006400u
#define ESP_RMT_SOURCE_MHZ 40u
#define ESP_RMT_CLOCK_TEXT "40 MHz (25 ns a tick)"
#define ESP_RMT_SHORTEST_TEXT "11 cycles of the crystal, 275 ns"

static inline void esp_rmt_start(void)
{
    PCR_RMT_CONF = PCR_RMT_CONF_RMT_CLK_EN_MASK | PCR_RMT_CONF_RMT_RST_EN_MASK;
    PCR_RMT_CONF = PCR_RMT_CONF_RMT_CLK_EN_MASK;
    PCR_RMT_SCLK_CONF = PCR_RMT_SCLK_CONF_SCLK_SEL(3) | PCR_RMT_SCLK_CONF_SCLK_DIV_B(1) | PCR_RMT_SCLK_CONF_SCLK_EN_MASK;
}

#endif
