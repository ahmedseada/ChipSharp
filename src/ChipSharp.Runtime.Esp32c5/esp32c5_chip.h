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
//   23  TWAI0 and TWAI1 (50, 52): Can, in a program that uses it alone (esp32c5_twai.c)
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

// ---- The shared layer's buses and PWM outputs (espressif_i2c.c, espressif_spi.c, espressif_pwm.c) ------------------

// How the messages name the chip and its pins
#define ESP_CHIP_NAME "ESP32-C5"
#define ESP_PINS_TEXT "GPIO0 to GPIO28"

// The crystal's speed in hertz: PCR_SYSCLK_CONF's CLK_XTAL_FREQ, in MHz (48 on the devkit; 40 on a board with the other
// crystal the chip takes). The clock sources of I2C, SPI, LEDC and the ADC are the crystal, so a bus's speed does not
// depend on the CPU's clock or the PLL.
static inline unsigned int c5_xtal_hz(void)
{
    unsigned int mhz = (PCR_SYSCLK_CONF & PCR_SYSCLK_CONF_CLK_XTAL_FREQ_MASK) >> PCR_SYSCLK_CONF_CLK_XTAL_FREQ_POS;
    return (mhz == 40u ? 40u : 48u) * 1000000u;
}

// I2C: one controller for programs, I2C0 (the other, LP_I2C, is the low-power core's), its GPIO matrix signals
// I2CEXT0_SCL 46 and I2CEXT0_SDA 47 (gpio_sig_map.h); CTR's SDA_FORCE_OUT and SCL_FORCE_OUT 0 for open-drain pins (the
// SVD: "0: Open drain output"); the bus is not cleared after a time-out
#define ESP_I2C_BUSES 1
#define ESP_I2C_BASE(bus) I2C0_SCL_LOW_PERIOD_ADDRESS
#define ESP_I2C_SIGNAL_SCL(bus) 46u
#define ESP_I2C_SIGNAL_SDA(bus) 47u
#define ESP_I2C_OPEN_DRAIN 0u
#define ESP_I2C_CLEAR_BUS 0
#define ESP_I2C_BUSES_TEXT "bus 0 (I2C0)"
#define ESP_I2C_NAME(n) "I2C0"
#define ESP_I2C_NUMBER(n) "0"
#define esp_i2c_source_hz c5_xtal_hz

// The controller's register clock on, through a reset (PCR_I2C_CONF; ESP-IDF's i2c_ll_enable_bus_clock and
// i2c_ll_reset_register), and its function clock the crystal over div_num + 1 (PCR_I2C_SCLK_CONF, SCLK_SEL 0: XTAL)
static inline void esp_i2c_reset(int bus)
{
    (void)bus;
    PCR_I2C_CONF = PCR_I2C_CONF_I2C_CLK_EN_MASK | PCR_I2C_CONF_I2C_RST_EN_MASK;
    PCR_I2C_CONF = PCR_I2C_CONF_I2C_CLK_EN_MASK;
}

static inline void esp_i2c_divider(int bus, unsigned int div_num)
{
    (void)bus;
    PCR_I2C_SCLK_CONF = PCR_I2C_SCLK_CONF_I2C_SCLK_DIV_NUM(div_num) | PCR_I2C_SCLK_CONF_I2C_SCLK_EN_MASK;
}

// SPI: GP-SPI2 (0x60081000), bus 0, its GPIO matrix signals FSPICLK 56, FSPIQ 57 (MISO), FSPID 58 (MOSI)
#define ESP_SPI_BUSES 1
#define ESP_SPI_BASE(bus) SPI2_SPI_CMD_ADDRESS
#define ESP_SPI_SIGNAL_SCK(bus) 56u
#define ESP_SPI_SIGNAL_MISO(bus) 57u
#define ESP_SPI_SIGNAL_MOSI(bus) 58u
#define ESP_SPI_FREQUENCY_MAX 26000000u
#define ESP_SPI_FREQUENCIES_TEXT "from 46875 to 26000000 Hz with the 48 MHz crystal"
#define ESP_SPI_BUSES_TEXT "bus 0 (SPI2, the general-purpose one)"
#define ESP_SPI_NAME(n) "SPI2"
#define ESP_SPI_CONTROLLER(bus) 0
#define ESP_SPI_BUS_NAME(n) "SPI0"
#define ESP_SPI_NUMBER(n) "0"
#define esp_spi_source_hz c5_xtal_hz

// The controller's clocks (ESP-IDF's spi_ll_enable_bus_clock, spi_ll_reset_register, spi_ll_set_clk_source,
// spi_ll_clk_source_pre_div and spi_ll_enable_clock): the register bus, a reset, the crystal as the source, no divider
static inline void esp_spi_clock(int bus)
{
    (void)bus;
    PCR_SPI2_CONF = PCR_SPI2_CONF_SPI2_CLK_EN_MASK | PCR_SPI2_CONF_SPI2_RST_EN_MASK;
    PCR_SPI2_CONF = PCR_SPI2_CONF_SPI2_CLK_EN_MASK;
    PCR_SPI2_CLKM_CONF = PCR_SPI2_CLKM_CONF_SPI2_CLKM_SEL(0) | PCR_SPI2_CLKM_CONF_SPI2_CLKM_DIV_NUM(0)
        | PCR_SPI2_CLKM_CONF_SPI2_CLKM_EN_MASK;
}

// The LEDC (0x60007000): 6 channels, their GPIO matrix signals LEDC_LS_SIG_OUT0-5, 0 to 5; a timer's resolution up to
// 20 bits (SOC_LEDC_TIMER_BIT_WIDTH), its CONF's fields (TIMER_DUTY_RES 0-4, CLK_DIV_TIMER 5-22, PAUSE 23, RST 24,
// PARA_UP 26); the crystal makes 1 Hz (48 MHz over the divider's most, 1024, and 2^20, is 0.04 Hz) to 1 MHz (5 bits)
#define ESP_LEDC_CHANNELS 6
#define ESP_LEDC_CHANNELS_TEXT "6"
#define ESP_LEDC_SIGNAL0 0u
#define ESP_LEDC_MAX_RESOLUTION 20u
#define ESP_LEDC_FREQUENCY_MIN 1
#define ESP_LEDC_FREQUENCY_MAX 1000000
#define ESP_LEDC_FREQUENCIES_TEXT "1 Hz to 1000000 Hz"
#define ESP_LEDC_TIMER_DUTY_RES_POS LEDC_TIMER0_CONF_TIMER_DUTY_RES_POS
#define ESP_LEDC_TIMER_CLK_DIV_POS LEDC_TIMER0_CONF_CLK_DIV_TIMER_POS
#define ESP_LEDC_TIMER_PAUSE LEDC_TIMER0_CONF_TIMER_PAUSE_MASK
#define ESP_LEDC_TIMER_RST LEDC_TIMER0_CONF_TIMER_RST_MASK
#define ESP_LEDC_TIMER_PARA_UP LEDC_TIMER0_CONF_TIMER_PARA_UP_MASK
#define ESP_LEDC_SIG_OUT_EN LEDC_CH0_CONF0_SIG_OUT_EN_CH_MASK
#define ESP_LEDC_IDLE_LV LEDC_CH0_CONF0_IDLE_LV_CH_MASK
#define ESP_LEDC_PARA_UP LEDC_CH0_CONF0_PARA_UP_CH_MASK
#define ESP_LEDC_DUTY_START LEDC_CH0_CONF1_DUTY_START_CH_MASK
#define esp_ledc_source_hz c5_xtal_hz

// The LEDC's clocks: the register clock and a reset, the function clock the crystal, the gamma RAM powered (ESP-IDF's
// ledc_hal_init and ledc_ll_enable_*: PCR_LEDC_PD_CTRL resets with the memory forced down); the register clock gate kept
// open, so that a setting takes effect without a read first
static inline void esp_ledc_start(void)
{
    PCR_LEDC_CONF = PCR_LEDC_CONF_LEDC_CLK_EN_MASK | PCR_LEDC_CONF_LEDC_RST_EN_MASK;
    PCR_LEDC_CONF = PCR_LEDC_CONF_LEDC_CLK_EN_MASK;
    PCR_LEDC_PD_CTRL &= ~PCR_LEDC_PD_CTRL_LEDC_MEM_FORCE_PD_MASK;
    PCR_LEDC_SCLK_CONF = PCR_LEDC_SCLK_CONF_LEDC_SCLK_SEL(0) | PCR_LEDC_SCLK_CONF_LEDC_SCLK_EN_MASK;
    LEDC_CONF = LEDC_CONF_CLK_EN_MASK;
}

// A duty's fade of one step that changes nothing, the C5's way: in the channel's gamma RAM (16 entries of 4 bytes a
// channel, from 0x60007400: ESP-IDF's esp32c5.peripherals.ld LEDC_GAMMA_RAM), one range (DUTY_INC 1 bit 0, DUTY_CYCLE 1
// bits 1-10, SCALE 0 bits 11-20, DUTY_NUM 1 bits 21-30) and the rest 0 (random data left in the RAM would make the output
// wrong), and GAMMA_CONF's ENTRY_NUM 1
static inline void esp_ledc_one_step(int channel)
{
    volatile uint32_t *entries = (volatile uint32_t *)(0x60007400u + 64u * (unsigned int)channel);
    entries[0] = 1u | (1u << 1) | (1u << 21);
    for (unsigned int entry = 1; entry < 16u; entry++)
    {
        entries[entry] = 0;
    }

    *(volatile uint32_t *)(LEDC_CH0_GAMMA_CONF_ADDRESS + 4u * (unsigned int)channel) = 1u;
}

// Bit streams (espressif_bitstream.h, which espressif_pwm.c compiles where this is defined): the RMT's 2 TX channels, 0
// and 1 (ESP-IDF v6.1.1's esp_hal_rmt/esp32c5/include/hal/rmt_ll.h, RMT_LL_TX_CANDIDATES_PER_INST 2: the C3's RMT, whose
// TRM v1.4 chapter 33 this follows; the C5's TRM was not read), at 0x60006000 (soc/esp32c5 reg_base.h DR_REG_RMT_BASE),
// channel 0's TX_CH0CONF0 at 0x60006010 (the SVD's name for the others' CH0_TX_CONF0, its fields the same); channel n's
// output the GPIO matrix's signal RMT_SIG_OUT0_IDX + n, 64 and 65 (gpio_sig_map.h); the RAM at 0x60006400
// (ld/esp32c5.peripherals.ld RMTMEM), 4 blocks of 48 words (soc_caps.h SOC_RMT_MEM_WORDS_PER_CHANNEL 48), the TX channels'
// the first 2. Its clocks are PCR's, not RMT_SYS_CONF's (rmt_ll.h): PCR_RMT_CONF's CLK_EN and its reset RST_EN
// (rmt_ll_enable_bus_clock, rmt_ll_reset_register); PCR_RMT_SCLK_CONF's SCLK_SEL 0, the crystal (rmt_ll_set_group_clock_src:
// 0 XTAL, 1 RC_FAST, 2 PLL_F80M), undivided (DIV_NUM 0, DIV_A 0, DIV_B 1), SCLK_EN: 48 MHz, 20.8 ns a tick; and the RAM's
// power PCR_RMT_PD_CTRL, which resets with MEM_FORCE_PD set: both force bits cleared, the RAM powered by the PMU
// (rmt_hal_init's rmt_ll_mem_power_by_pmu). An entry must be longer than 5 APB cycles and 6 of the RMT's clock (C3 TRM
// 33.3.2): behind ESP-IDF's bootloader, whose CPU clock the runtime keeps, APB is 40 MHz (AHB at most 48 MHz on the PLL:
// ESP-IDF's clk_ll_ahb_set_divider), so 12 cycles of the 48 MHz crystal, 250 ns, not the others' 11
#define ESP_RMT_TX_CHANNELS 2
#define ESP_RMT_TX_CHANNELS_TEXT "2"
#define ESP_RMT_SIGNAL0 64u
#define ESP_RMT_TX_CONF0_ADDRESS RMT_TX_CH0CONF0_ADDRESS
#define ESP_RMT_RAM 0x60006400u
#define ESP_RMT_SOURCE_MHZ 48u
#define ESP_RMT_SHORTEST_CYCLES 12u
#define ESP_RMT_CLOCK_TEXT "48 MHz (20.8 ns a tick)"
#define ESP_RMT_SHORTEST_TEXT "12 cycles of the crystal, 250 ns"

static inline void esp_rmt_start(void)
{
    PCR_RMT_CONF = PCR_RMT_CONF_RMT_CLK_EN_MASK | PCR_RMT_CONF_RMT_RST_EN_MASK;
    PCR_RMT_CONF = PCR_RMT_CONF_RMT_CLK_EN_MASK;
    PCR_RMT_PD_CTRL &= ~(PCR_RMT_PD_CTRL_RMT_MEM_FORCE_PD_MASK | PCR_RMT_PD_CTRL_RMT_MEM_FORCE_PU_MASK);
    PCR_RMT_SCLK_CONF = PCR_RMT_SCLK_CONF_RMT_SCLK_SEL(0) | PCR_RMT_SCLK_CONF_RMT_SCLK_DIV_B(1)
        | PCR_RMT_SCLK_CONF_RMT_SCLK_EN_MASK;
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
