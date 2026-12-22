// ChipSharp runtime for the Espressif ESP32-C3: what the runtime's C files share (the chip's registers, how an interrupt
// is routed to the CPU, the few helpers every file uses), and the chip's half of the shared Espressif layer (espressif.h,
// src/ChipSharp.Runtime.Espressif: its pins, SYSTIMER's time and events, the USB console, the failures, I2C, SPI and PWM
// are the layer's, written once for the C5, the S3, the C6 and the C3; this header has what is the C3's in them). Only
// the runtime's own files and the layer's include it; the hardware contract's functions are in the layer's files and
// esp32c3_runtime.c (waiting for an interrupt), esp32c3_uart.c (UART0 and the uart event), esp32c3_console.c (the console
// on UART0, when the target's "consolePort" says so), esp32c3_adc.c (the ADC and the temperature sensor).
//
// The C3 is two of the chips before it: its core and its trap model are the C6's (a RISC-V core whose mtvec is in
// vectored mode, its lines enabled, prioritized and thresholded by the interrupt controller), and its peripherals the
// S3's generation (no PCR: the clocks and resets are SYSTEM's PERIP_CLK_EN0/1 and PERIP_RST_EN0/1; UART_CLK_CONF in the
// UART, I2C_CLK_CONF in I2C0, CLK_GATE in GP-SPI2, LEDC_CONF's APB_CLK_SEL, a duty's fade in CONF1; the RTC watchdogs in
// RTC_CNTL). Its GPIO block is the C6's layout with 22 pins: an 8-bit OUT_SEL whose simple output is 128, and
// GPIO_FUNCn_IN_SEL_CFG's matrix bit SEL at bit 6, after a 5-bit IN_SEL (the SVD; gpio_struct.h).
//
// Interrupts. A peripheral's interrupt is a source of the interrupt matrix (esp32c3_interrupts.h, ESP-IDF's
// soc/interrupts.h: 62 sources), whose map register (base + 4 * source) holds the CPU interrupt line to raise, 1 to 31
// (0 is none; hal/interrupt_intc_ll.h). INTC (INTERRUPT_CORE0's CPU_INT_* registers, in the SVD) then takes the line
// when it is enabled (CPU_INT_ENABLE), its priority is at least the threshold, and interrupts are on (mstatus.MIE); the
// core jumps to the vector table's entry for the line (mtvec in vectored mode: riscv32_vectored.S, each entry the one
// trap entry) and the trap entry's dispatch (riscv32_vectors.c) runs chipsharp_isr_irq<line>, mcause's number. There is
// no mie to set, unlike the C6: the ROM's esprv_intc_int_enable, which ESP-IDF calls for the C3, sets CPU_INT_ENABLE's
// bits and nothing more, and neither the ROM nor ESP-IDF ever writes the C3's mie (targets/chip/esp32c3.json says how
// this was found). Every line the runtime uses is level-triggered, priority 1 over a threshold of 1 (ESP-IDF's
// RVHAL_INTR_ENABLE_THRESH): the line stays high until the handler clears the source. ESP-IDF keeps line 1 for Wi-Fi
// and 6 "permanently disabled" (esp_cpu_intr.c), so the runtime's lines are 16 to 22, the C6's numbers. They are the
// target's "interrupts" table (targets/chip/esp32c3.json) for the three events a program's [Interrupt] methods handle:
//
//   16  alarm 0 of SYSTIMER (source SYSTIMER_TARGET0, 37): the end of a delay           espressif_runtime.c
//   17  alarm 1 (SYSTIMER_TARGET1, 38): the timer event                                 espressif_events.c
//   18  GPIO (16): the pin event                                                        espressif_events.c
//   19  the uart event: UART0 (21) while a program watches it, and the software interrupt FROM_CPU_INTR0 (50)
//       that runs it for bytes that were already there                                   esp32c3_uart.c
//   20  UART0 (21) while a program has it open and does not watch it: the runtime's handler fills the receive
//       buffer                                                                           esp32c3_uart.c
//   21  USB Serial/JTAG (USB_DEVICE, 26): a packet came from the host, which wakes Console.Read  espressif_usb_console.c
//   22  UART0 (21) with the console on it ("consolePort": "uart0") and no program's Uart on it: a byte came, which
//       wakes Console.Read                                                               esp32c3_console.c
//   23  TWAI (25): Can, in a program that uses it alone (espressif_twai.c with esp32c3_twai.h)
//
// The handlers run one at a time (the trap turns MIE off, MRET turns it back on), all at the same priority.

#ifndef ESP32C3_CHIP_H
#define ESP32C3_CHIP_H

#include "chipsharp_hardware.h"
#include "esp32c3_registers.h"
#include "esp32c3_interrupts.h"
#include "esp32c3_pins.h"
// the target's settings (Esp32c3Runtime writes it): C3_CONSOLE_UART0, 1 when "consolePort" is "uart0"
#include "esp32c3_config.h"

// ---- The shared layer's data (espressif.h says what each is) -----------------------------------------------------

// The pins GPIO0 to GPIO21, in GPIO_OUT and its friends (one bank; SOC_GPIO_PIN_COUNT 22)
#define ESP_PIN_COUNT 22
#define ESP_GPIO_BANKS 1

static inline int esp_is_pin(int pin)
{
    return pin >= 0 && pin < ESP_PIN_COUNT;
}

// The pins whose edge interrupt asks the CPU (GPIO_PCPU_INT, the C6's)
#define ESP_GPIO_CPU_INT GPIO_PCPU_INT

// IO MUX function 1 is the GPIO matrix on every pin (io_mux_reg.h PIN_FUNC_GPIO); GPIO_FUNCn_IN_SEL_CFG's SEL (bit 6:
// the SVD, after the 5-bit IN_SEL and IN_INV_SEL) takes an input signal from the matrix; the simple GPIO output is
// signal 128 (gpio_sig_map.h SIG_GPIO_OUT_IDX, the C6's)
#define ESP_IO_MUX_GPIO 1u
#define ESP_IN_SEL_MATRIX 0x40u
#define ESP_SIMPLE_GPIO_OUTPUT 128u

// SYSTIMER's ticks: 16 a microsecond (the 40 MHz crystal over 2.5; esp_hw_support's port/esp32c3/systimer.c)
#define ESP_TICKS_PER_MICROSECOND 16u

// The interrupt sources the shared layer routes, and the lines they go to (above)
#define ESP_SOURCE_SYSTIMER_TARGET0 ESP32C3_IRQ_SYSTIMER_TARGET0
#define ESP_SOURCE_SYSTIMER_TARGET1 ESP32C3_IRQ_SYSTIMER_TARGET1
#define ESP_SOURCE_GPIO ESP32C3_IRQ_GPIO
#define ESP_SOURCE_USB_SERIAL_JTAG ESP32C3_IRQ_USB_DEVICE
#define ESP_LINE_DELAY 16
#define ESP_LINE_TIMER_EVENT 17
#define ESP_LINE_PIN_EVENT 18
#define ESP_LINE_USB_RECEIVE 21

// The console: the USB Serial/JTAG port (the default), or UART0 alone ("consolePort": "uart0": esp32c3_console.c), which
// the program's Uart port 0 then shares, as on the S3
#if C3_CONSOLE_UART0
#define ESP_CONSOLE_UART 1
#define ESP_CONSOLE_USB 0
// UART0's pins, Uart's port 0's too (espressif_usb_console.c's ConsolePort opens the port on them)
#define ESP_CONSOLE_UART_TX ESP32C3_U0TXD_PIN
#define ESP_CONSOLE_UART_RX ESP32C3_U0RXD_PIN
#else
#define ESP_CONSOLE_UART 0
#define ESP_CONSOLE_USB 1
#endif

// The C3's own lines (esp32c3_uart.c, esp32c3_console.c)
#define C3_LINE_UART_EVENT 19u
#define C3_LINE_UART_RECEIVE 20u
#define C3_LINE_CONSOLE_UART 22u

// INTC: a line's priority (1, the lowest that interrupts) and the threshold it must reach (ESP-IDF's
// RVHAL_INTR_ENABLE_THRESH); the lines the runtime may use (16 to 22)
#define C3_PRIORITY 1u
#define C3_THRESHOLD 1u
#define C3_FIRST_LINE 16u
#define C3_LAST_LINE 22u

// The interrupt matrix's map register of a source: base + 4 * source (hal/interrupt_intc_ll.h; source 0's register is
// MAC_INTR_MAP)
#define C3_MAP(source) (*(volatile uint32_t *)(INTERRUPT_CORE0_MAC_INTR_MAP_ADDRESS + 4u * (unsigned int)(source)))

// A line's priority register: CPU_INT_PRI_0 + 4 * line (interrupt_core0_reg.h)
#define C3_PRIORITY_OF(line) (*(volatile uint32_t *)(INTERRUPT_CORE0_CPU_INT_PRI_0_ADDRESS + 4u * (unsigned int)(line)))

// ---- The shared layer's helpers: interrupts on the RISC-V core and INTC ----------------------------------------------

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
    C3_MAP(source) = line;
}

// The CPU takes the line: level-triggered, priority 1, enabled in CPU_INT_ENABLE, as the ROM's esprv_intc_int_enable
// (esp32c3.rom.ld 0x400005e8: CPU_INT_ENABLE |= mask, nothing else) and ESP-IDF's esprv_int_enable for the C3 do. The
// enable register is shared by every line, so interrupts are off around its read and write.
static inline void esp_enable(unsigned int line)
{
    unsigned int enabled = esp_interrupts_off();
    INTERRUPT_CORE0_CPU_INT_TYPE &= ~(1u << line);
    C3_PRIORITY_OF(line) = C3_PRIORITY;
    INTERRUPT_CORE0_CPU_INT_ENABLE |= 1u << line;
    esp_interrupts_back(enabled);
}

// Nothing the ROM left may interrupt before the runtime says so: no source routed, no line enabled, every line's
// priority 0, the lines level-triggered and their edges cleared, the threshold 1, so that a line of priority 1 or more
// interrupts once enabled.
static inline void esp_quiet_interrupts(void)
{
    for (unsigned int source = 0; source < INTERRUPT_SOURCES; source++)
    {
        C3_MAP(source) = 0;
    }

    INTERRUPT_CORE0_CPU_INT_ENABLE = 0;
    for (unsigned int line = 0; line < CPU_INTERRUPT_LINES; line++)
    {
        C3_PRIORITY_OF(line) = 0;
    }

    INTERRUPT_CORE0_CPU_INT_TYPE = 0;
    INTERRUPT_CORE0_CPU_INT_CLEAR = 0xffffffffu;
    INTERRUPT_CORE0_CPU_INT_CLEAR = 0;
    INTERRUPT_CORE0_CPU_INT_THRESH = C3_THRESHOLD;
}

// A peripheral's clock on and its reset pulsed (ESP-IDF's *_ll_enable_bus_clock and *_ll_reset_register for the C3): a
// bit of SYSTEM_PERIP_CLK_EN0 and of SYSTEM_PERIP_RST_EN0 (or of the ...1 registers), with interrupts off, as other
// files change the same registers.
static inline void c3_peripheral_on(volatile uint32_t *clock, volatile uint32_t *reset, uint32_t bit)
{
    unsigned int enabled = esp_interrupts_off();
    *clock |= bit;
    *reset |= bit;
    *reset &= ~bit;
    esp_interrupts_back(enabled);
}

// SYSTIMER's clock on and out of reset (SYSTEM_PERIP_CLK_EN0's SYSTIMER_CLK_EN, set from reset, and PERIP_RST_EN0's
// SYSTIMER_RST, clear from reset: ESP-IDF's systimer_ll_enable_bus_clock and _reset_register for the C3). Its counter's
// clock is the crystal's: there is nothing else to choose. It is not reset: the ROM has started it.
static inline void esp_systimer_clock_on(void)
{
    SYSTEM_PERIP_CLK_EN0 |= SYSTEM_PERIP_CLK_EN0_SYSTIMER_CLK_EN_MASK;
    SYSTEM_PERIP_RST_EN0 &= ~SYSTEM_PERIP_RST_EN0_SYSTIMER_RST_MASK;
}

// ---- The shared layer's buses and PWM outputs (espressif_i2c.c, espressif_spi.c, espressif_pwm.c) ------------------
//
// The C3's I2C0, GP-SPI2 and LEDC take the 40 MHz crystal (the chip takes no other: SOC_XTAL_SUPPORT_40M), so a bus's
// speed and a PWM output's frequency do not depend on APB or the CPU's clock. Their clocks and resets are bits of
// SYSTEM_PERIP_CLK_EN0 and SYSTEM_PERIP_RST_EN0, the same bit in each (I2C_EXT0 7, SPI2 6, LEDC 11: the SVD), shared with
// the other peripherals.

// How the messages name the chip and its pins
#define ESP_CHIP_NAME "ESP32-C3"
#define ESP_PINS_TEXT "GPIO0 to GPIO21"

// The crystal's speed in hertz: 40 MHz, the one crystal the C3 takes (soc_caps.h SOC_XTAL_SUPPORT_40M; SYSCLK_CONF's
// CLK_XTAL_FREQ says 40)
#define C3_XTAL_HZ 40000000u

static inline unsigned int c3_xtal_hz(void)
{
    return C3_XTAL_HZ;
}

// I2C: one controller, I2C0 (0x60013000), its GPIO matrix signals I2CEXT0_SCL 53 and I2CEXT0_SDA 54 (gpio_sig_map.h);
// CTR's SDA_FORCE_OUT and SCL_FORCE_OUT 1 for open-drain pins (ESP-IDF's i2c_ll_enable_pins_open_drain for the C3: the
// S3's, not the C6's); the bus is not cleared after a time-out (soc_caps.h has no SOC_I2C_SUPPORT_HW_CLR_BUS)
#define ESP_I2C_BUSES 1
#define ESP_I2C_BASE(bus) I2C0_SCL_LOW_PERIOD_ADDRESS
#define ESP_I2C_SIGNAL_SCL(bus) 53u
#define ESP_I2C_SIGNAL_SDA(bus) 54u
#define ESP_I2C_OPEN_DRAIN (I2C0_CTR_SDA_FORCE_OUT_MASK | I2C0_CTR_SCL_FORCE_OUT_MASK)
#define ESP_I2C_CLEAR_BUS 0
#define ESP_I2C_BUSES_TEXT "bus 0 (I2C0)"
#define ESP_I2C_NAME(n) "I2C0"
#define ESP_I2C_NUMBER(n) "0"
#define esp_i2c_source_hz c3_xtal_hz

// The controller's clock on, through a reset (i2c_ll_enable_bus_clock, i2c_ll_reset_register); its function clock the
// crystal over div_num + 1: its own I2C_CLK_CONF (SCLK_SEL 0: XTAL, SCLK_ACTIVE; i2c_ll_set_source_clk,
// i2c_ll_master_set_bus_timing)
static inline void esp_i2c_reset(int bus)
{
    (void)bus;
    c3_peripheral_on(&SYSTEM_PERIP_CLK_EN0, &SYSTEM_PERIP_RST_EN0, SYSTEM_PERIP_CLK_EN0_I2C_EXT0_CLK_EN_MASK);
}

static inline void esp_i2c_divider(int bus, unsigned int div_num)
{
    (void)bus;
    I2C0_CLK_CONF = I2C0_CLK_CONF_SCLK_DIV_NUM(div_num) | I2C0_CLK_CONF_SCLK_ACTIVE_MASK;
}

// SPI: GP-SPI2 (0x60024000, FSPI), bus 0, its GPIO matrix signals FSPICLK 63, FSPIQ 64 (MISO), FSPID 65 (MOSI)
// (gpio_sig_map.h). The crystal over pre * n: 20 MHz at most (pre 1, n 2), 39062 Hz at least (pre 16, n 64)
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
#define esp_spi_source_hz c3_xtal_hz

// The controller's clock on, through a reset (spi_ll_enable_bus_clock, spi_ll_reset_register), and its own CLK_GATE:
// the register clock (CLK_EN), the module's clock (MST_CLK_ACTIVE), the crystal (MST_CLK_SEL 0: XTAL; 1 is the PLL's
// 80 MHz; spi_ll_set_clk_source for the C3)
static inline void esp_spi_clock(int bus)
{
    (void)bus;
    c3_peripheral_on(&SYSTEM_PERIP_CLK_EN0, &SYSTEM_PERIP_RST_EN0, SYSTEM_PERIP_CLK_EN0_SPI2_CLK_EN_MASK);
    SPI2_CLK_GATE = SPI2_CLK_GATE_CLK_EN_MASK | SPI2_CLK_GATE_MST_CLK_ACTIVE_MASK;
}

// The LEDC (0x60019000): 6 channels (SOC_LEDC_CHANNEL_NUM), their GPIO matrix signals LEDC_LS_SIG_OUT0-5, 45 to 50
// (gpio_sig_map.h); a timer's counter has up to 14 bits (SOC_LEDC_TIMER_BIT_WIDTH), its CONF's fields (DUTY_RES 0-3,
// CLK_DIV 4-21, PAUSE 22, RST 23, TICK_SEL 24, PARA_UP 25: the SVD, the S3's). A duty of 100% (2^DUTY_RES) is broken at
// the widest resolution, 14 bits, on the C3 as on the S3 (ESP-IDF's ledc.c: "On ESP32, ESP32S2, ESP32S3, ESP32C3, ...
// due to a hardware bug, 100% duty cycle (i.e. 2**duty_res) is not reachable when the binded timer selects the maximum
// duty resolution"), so the runtime takes 13 at most. The timers' source is LEDC_CONF's APB_CLK_SEL (ledc_ll.h
// ledc_ll_set_slow_clk_sel: 1 APB_CLK, 2 RC_FAST, 3 XTAL; a timer's TICK_SEL 0 takes it): the crystal, 40 MHz. It makes
// 5 Hz (40 MHz over the divider's most, 1024, and 2^13, is 4.8 Hz) to 1 MHz (5 bits)
#define ESP_LEDC_CHANNELS 6
#define ESP_LEDC_CHANNELS_TEXT "6"
#define ESP_LEDC_SIGNAL0 45u
#define ESP_LEDC_MAX_RESOLUTION 13u
#define ESP_LEDC_FREQUENCY_MIN 5
#define ESP_LEDC_FREQUENCY_MAX 1000000
#define ESP_LEDC_FREQUENCIES_TEXT "5 Hz to 1000000 Hz"
#define ESP_LEDC_TIMER_DUTY_RES_POS LEDC_TIMER0_CONF_DUTY_RES_POS
#define ESP_LEDC_TIMER_CLK_DIV_POS LEDC_TIMER0_CONF_CLK_DIV_POS
#define ESP_LEDC_TIMER_PAUSE LEDC_TIMER0_CONF_PAUSE_MASK
#define ESP_LEDC_TIMER_RST LEDC_TIMER0_CONF_RST_MASK
#define ESP_LEDC_TIMER_PARA_UP LEDC_TIMER0_CONF_PARA_UP_MASK
#define ESP_LEDC_SIG_OUT_EN LEDC_CH0_CONF0_SIG_OUT_EN_MASK
#define ESP_LEDC_IDLE_LV LEDC_CH0_CONF0_IDLE_LV_MASK
#define ESP_LEDC_PARA_UP LEDC_CH0_CONF0_PARA_UP_MASK
#define ESP_LEDC_DUTY_START LEDC_CH0_CONF1_DUTY_START_MASK
#define esp_ledc_source_hz c3_xtal_hz

// The LEDC's clock on, through a reset (ledc_ll_enable_bus_clock, ledc_ll_enable_reset_reg), its timers on the crystal
// (APB_CLK_SEL 3), the register clock gate kept open (CLK_EN) so that a setting takes effect without a read first
static inline void esp_ledc_start(void)
{
    c3_peripheral_on(&SYSTEM_PERIP_CLK_EN0, &SYSTEM_PERIP_RST_EN0, SYSTEM_PERIP_CLK_EN0_LEDC_CLK_EN_MASK);
    LEDC_CONF = LEDC_CONF_APB_CLK_SEL(3) | LEDC_CONF_CLK_EN_MASK;
}

// A duty's fade of one step that changes nothing, the S3's way: in the channel's CONF1 (ESP-IDF's ledc_duty_config with
// ledc_ll_set_duty_direction, _num, _cycle and _scale: DUTY_INC 1, DUTY_NUM 1, DUTY_CYCLE 1, DUTY_SCALE 0); DUTY_START
// follows
static inline void esp_ledc_one_step(int channel)
{
    *(volatile uint32_t *)(LEDC_CH0_CONF1_ADDRESS + 0x14u * (unsigned int)channel) = LEDC_CH0_CONF1_DUTY_INC_MASK
        | LEDC_CH0_CONF1_DUTY_NUM(1) | LEDC_CH0_CONF1_DUTY_CYCLE(1);
}

// Bit streams (espressif_bitstream.h, which espressif_pwm.c compiles where this is defined): the RMT's 2 TX channels, 0
// and 1 (TRM v1.4, 33.1: "Channels 0 ~ 1 (TX channels) are dedicated to transmit signals"; ESP-IDF v6.1.1's
// esp_hal_rmt/esp32c3/include/hal/rmt_ll.h, RMT_LL_TX_CANDIDATES_PER_INST 2), at 0x60016000 (soc/esp32c3 reg_base.h
// DR_REG_RMT_BASE), channel 0's CH0_TX_CONF0 at 0x60016010 (the SVD); channel n's output the GPIO matrix's signal
// RMT_SIG_OUT0_IDX + n, 51 and 52 (gpio_sig_map.h); the RAM at 0x60016400 (ld/esp32c3.peripherals.ld RMTMEM; TRM
// 33.3.2: "RMT base address + 0x400"), 4 blocks of 48 words (soc_caps.h SOC_RMT_MEM_WORDS_PER_CHANNEL 48), the TX
// channels' the first 2. Its clock SYSTEM_PERIP_CLK_EN0's RMT_CLK_EN (bit 9) and its reset SYSTEM_PERIP_RST_EN0's RMT_RST
// (bit 9: rmt_ll_enable_bus_clock, rmt_ll_reset_register); the channels' clock RMT_SYS_CONF's: SCLK_SEL 3, the crystal
// (rmt_ll_set_group_clock_src: 1 APB, 2 RC_FAST, 3 XTAL; TRM 33.3.3), undivided (SCLK_DIV_NUM 0, DIV_A 0, DIV_B 1, as
// ESP-IDF sets a divider of 1), SCLK_ACTIVE: 40 MHz, 25 ns a tick
#define ESP_RMT_TX_CHANNELS 2
#define ESP_RMT_TX_CHANNELS_TEXT "2"
#define ESP_RMT_SIGNAL0 51u
#define ESP_RMT_TX_CONF0_ADDRESS RMT_CH0_TX_CONF0_ADDRESS
#define ESP_RMT_RAM 0x60016400u
#define ESP_RMT_SOURCE_MHZ 40u
#define ESP_RMT_CLOCK_TEXT "40 MHz (25 ns a tick)"
#define ESP_RMT_SHORTEST_TEXT "11 cycles of the crystal, 275 ns"

static inline void esp_rmt_start(void)
{
    c3_peripheral_on(&SYSTEM_PERIP_CLK_EN0, &SYSTEM_PERIP_RST_EN0, SYSTEM_PERIP_CLK_EN0_RMT_CLK_EN_MASK);
    RMT_SYS_CONF = RMT_SYS_CONF_SCLK_SEL(3) | RMT_SYS_CONF_SCLK_DIV_B(1) | RMT_SYS_CONF_SCLK_ACTIVE_MASK;
}

// esp32c3_runtime.c: waiting for an interrupt without the race of "check, then wfi" (the interrupt comes in between and
// the core sleeps for one that may never come). chipsharp_c3_sleep returns at once when *woken is not 0, else sleeps
// (wfi) until an interrupt. A handler that ends the wait calls chipsharp_c3_wake on the same flag: it sets it, and when
// it interrupted chipsharp_c3_sleep before its wfi, makes the core start it again (mepc back to its check), which then
// sees the flag. Interrupts must be on, or nothing wakes the core; with them off the caller polls instead.
void chipsharp_c3_sleep(volatile unsigned int *woken);
void chipsharp_c3_wake(volatile unsigned int *woken);
#define esp_sleep chipsharp_c3_sleep
#define esp_wake chipsharp_c3_wake

#endif
