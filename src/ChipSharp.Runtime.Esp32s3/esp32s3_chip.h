// ChipSharp runtime for the Espressif ESP32-S3: what the runtime's C files share (the chip's registers, how an interrupt
// is routed to core 0, the few helpers every file uses), and the chip's half of the shared Espressif layer (espressif.h,
// src/ChipSharp.Runtime.Espressif: its pins, SYSTIMER's time and events, the USB console and the failures are the
// layer's, written once for the C5 and the S3; this header has what is the S3's in them, and its data for the layer's
// I2C, SPI and LEDC). Only the runtime's own files and the layer's include it; the hardware contract's functions are in
// the layer's files, esp32s3_uart.c (UART0, the console's second port), esp32s3_serial.c (Uart's ports, UART0 to
// UART2), esp32s3_adc.c (the SAR ADCs and the temperature sensor) and the Xtensa runtime's.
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
//   5  the uart event: the UARTs (27, 28, 29) a program watches, and the software interrupt FROM_CPU_INTR0 (79) that
//      runs it for bytes that were already there                                       esp32s3_serial.c
//   8  UART0 (27): a byte came on the console's second port, which wakes Console.Read  esp32s3_uart.c
//   9  USB Serial/JTAG (96): a packet came from the host, which wakes Console.Read     espressif_usb_console.c
//  12  the UARTs (27, 28, 29) a program has open and does not watch: the runtime's handler fills their receive
//      buffers                                                                         esp32s3_serial.c
//  13  I2C_EXT0 and I2C_EXT1 (42, 43), and FROM_CPU_INTR1 (80) for what Read and Reply let go on, in a program with
//      I2cTarget                                                                       esp32s3_i2c_target.c
//  17  TWAI (37): a CAN frame came, in a program with Can                              espressif_twai.c
//  18  GPIO_NMI (17): the select pins' rising edges, in a program with SpiPeripheral   espressif_spi_peripheral.c
//
// (None of those is left free; the I2C target's and the SPI peripheral's events have the numbers 32 and 33, past the core's.) The I2C
// controllers, SPI and the LEDC use no interrupt while the chip is the bus's controller: they poll. SYSTIMER's interrupts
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

// UART0's pins, Uart's port 0's too (espressif_usb_console.c's ConsolePort opens the port on them)
#define ESP_CONSOLE_UART_TX 43
#define ESP_CONSOLE_UART_RX 44

// The S3's own: UART0's interrupt for the console, the uart event's and the Uart ports' receive interrupts
// (esp32s3_serial.c), and the interrupt that takes nothing (a core's internal one)
#define S3_LINE_UART0 8
#define S3_LINE_UART_EVENT 5
#define S3_LINE_UART_RECEIVE 12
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

// ---- The shared layer's buses and PWM outputs (espressif_i2c.c, espressif_spi.c, espressif_pwm.c) ------------------
//
// The S3's I2C controllers, GP-SPI2 and GP-SPI3, and LEDC take the 40 MHz crystal (the chip takes no other:
// SOC_XTAL_SUPPORT_40M), so a bus's speed and a PWM output's frequency do not depend on APB (40 MHz now, as the CPU runs
// on the crystal; 80 MHz on the PLL) or the CPU's clock. Their clocks and resets are bits of SYSTEM_PERIP_CLK_EN0 and
// SYSTEM_PERIP_RST_EN0, the same bit in each (I2C_EXT0 7, I2C_EXT1 18, SPI2 6, SPI3 16, LEDC 11: system_reg.h), shared
// with the other peripherals.

// How the messages name the chip and its pins
#define ESP_CHIP_NAME "ESP32-S3"
#define ESP_PINS_TEXT "GPIO0 to GPIO21 and GPIO26 to GPIO48"

#define S3_XTAL_HZ 40000000u

// A peripheral's clock on and its reset pulsed (ESP-IDF's *_ll_enable_bus_clock and *_ll_reset_register for the S3): bit
// of SYSTEM_PERIP_CLK_EN0 and of SYSTEM_PERIP_RST_EN0 (or of the ...1 registers), with interrupts masked, as other files
// change the same registers.
static inline void s3_peripheral_on(volatile uint32_t *clock, volatile uint32_t *reset, uint32_t bit)
{
    unsigned int ps = esp_interrupts_off();
    *clock |= bit;
    *reset |= bit;
    *reset &= ~bit;
    esp_interrupts_back(ps);
}

// I2C: I2C0 (0x60013000) and I2C1 (0x60027000), buses 0 and 1, their GPIO matrix signals I2CEXT0_SCL 89, I2CEXT0_SDA 90,
// I2CEXT1_SCL 91, I2CEXT1_SDA 92 (gpio_sig_map.h); CTR's SDA_FORCE_OUT and SCL_FORCE_OUT 1 for open-drain pins (the SVD:
// "1: open drain output"; ESP-IDF's i2c_ll_enable_pins_open_drain); the bus cleared after a time-out
// (SOC_I2C_SUPPORT_HW_CLR_BUS)
#define ESP_I2C_BUSES 2
#define ESP_I2C_BASE(bus) ((bus) == 0 ? I2C0_SCL_LOW_PERIOD_ADDRESS : I2C1_SCL_LOW_PERIOD_ADDRESS)
#define ESP_I2C_SIGNAL_SCL(bus) (89u + 2u * (unsigned int)(bus))
#define ESP_I2C_SIGNAL_SDA(bus) (90u + 2u * (unsigned int)(bus))
#define ESP_I2C_OPEN_DRAIN (I2C0_CTR_SDA_FORCE_OUT_MASK | I2C0_CTR_SCL_FORCE_OUT_MASK)
#define ESP_I2C_CLEAR_BUS 1
#define ESP_I2C_BUSES_TEXT "buses 0 and 1 (I2C0 and I2C1)"
#define ESP_I2C_NAME(n) "I2C{" #n "}"
#define ESP_I2C_NUMBER(n) "{" #n "}"

static inline unsigned int esp_i2c_source_hz(void)
{
    return S3_XTAL_HZ;
}

// The controller's clock on, through a reset (i2c_ll_enable_bus_clock, i2c_ll_reset_register); its function clock the
// crystal over div_num + 1: its own I2C_CLK_CONF (SCLK_SEL 0: XTAL, SCLK_ACTIVE; i2c_ll_set_source_clk,
// i2c_ll_master_set_bus_timing)
static inline void esp_i2c_reset(int bus)
{
    s3_peripheral_on(&SYSTEM_PERIP_CLK_EN0, &SYSTEM_PERIP_RST_EN0, bus == 0
        ? SYSTEM_PERIP_CLK_EN0_I2C_EXT0_CLK_EN_MASK : SYSTEM_PERIP_CLK_EN0_I2C_EXT1_CLK_EN_MASK);
}

static inline void esp_i2c_divider(int bus, unsigned int div_num)
{
    *(bus == 0 ? &I2C0_CLK_CONF : &I2C1_CLK_CONF) = I2C0_CLK_CONF_SCLK_DIV_NUM(div_num) | I2C0_CLK_CONF_SCLK_ACTIVE_MASK;
}

// SPI: GP-SPI2 (0x60024000, FSPI) bus 0 and GP-SPI3 (0x60025000) bus 1, their GPIO matrix signals FSPICLK 101, FSPIQ 102
// (MISO), FSPID 103 (MOSI), SPI3_CLK 66, SPI3_Q 67, SPI3_D 68 (gpio_sig_map.h); the crystal over 2 (20 MHz) to over 1024
// (39062 Hz)
#define ESP_SPI_BUSES 2
#define ESP_SPI_BASE(bus) ((bus) == 0 ? SPI2_CMD_ADDRESS : SPI3_CMD_ADDRESS)
#define ESP_SPI_SIGNAL_SCK(bus) ((bus) == 0 ? 101u : 66u)
#define ESP_SPI_SIGNAL_MISO(bus) ((bus) == 0 ? 102u : 67u)
#define ESP_SPI_SIGNAL_MOSI(bus) ((bus) == 0 ? 103u : 68u)
#define ESP_SPI_FREQUENCY_MAX 20000000u
#define ESP_SPI_FREQUENCIES_TEXT "from 39063 to 20000000 Hz, the 40 MHz crystal over 1024 to over 2"
#define ESP_SPI_BUSES_TEXT "buses 0 (SPI2, FSPI) and 1 (SPI3)"
#define ESP_SPI_NAME(n) "SPI{" #n "}"
#define ESP_SPI_CONTROLLER(bus) ((bus) + 2)
#define ESP_SPI_BUS_NAME(n) "SPI bus {" #n "}"
#define ESP_SPI_NUMBER(n) "{" #n "}"

static inline unsigned int esp_spi_source_hz(void)
{
    return S3_XTAL_HZ;
}

// The controller's clock on, through a reset (spi_ll_enable_bus_clock, spi_ll_reset_register), and its own CLK_GATE:
// the register clock (CLK_EN), the module's clock (MST_CLK_ACTIVE), the crystal (MST_CLK_SEL 0: XTAL; 1 is the PLL's
// 80 MHz; spi_ll_set_clk_source)
static inline void esp_spi_clock(int bus)
{
    s3_peripheral_on(&SYSTEM_PERIP_CLK_EN0, &SYSTEM_PERIP_RST_EN0, bus == 0
        ? SYSTEM_PERIP_CLK_EN0_SPI2_CLK_EN_MASK : SYSTEM_PERIP_CLK_EN0_SPI3_CLK_EN_MASK);
    *(volatile uint32_t *)(__UINTPTR_TYPE__)(ESP_SPI_BASE(bus) + (SPI2_CLK_GATE_ADDRESS - SPI2_CMD_ADDRESS)) =
        SPI2_CLK_GATE_CLK_EN_MASK | SPI2_CLK_GATE_MST_CLK_ACTIVE_MASK;
}

// The LEDC (0x60019000): 8 low-speed channels (SOC_LEDC_CHANNEL_NUM), their GPIO matrix signals LEDC_LS_SIG_OUT0-7, 73
// to 80; a timer's counter has up to 14 bits (SOC_LEDC_TIMER_BIT_WIDTH), its CONF's fields (DUTY_RES 0-3, CLK_DIV 4-21,
// PAUSE 22, RST 23, TICK_SEL 24, PARA_UP 25: the SVD). A duty of 100% (2^DUTY_RES) is broken at the widest resolution, 14
// bits, on the S3 (ESP-IDF's ledc.c, ledc_set_duty_and_update: "due to a hardware bug, 100% duty cycle (i.e. 2**duty_res)
// is not reachable when the binded timer selects the maximum duty resolution"; the ESP32's runtime keeps to 19 of its 20
// bits for the same bug), so the runtime takes 13 at most. The timers' source is LEDC_CONF's APB_CLK_SEL (ledc_ll.h
// ledc_ll_set_slow_clk_sel: 1 APB_CLK, 2 RC_FAST, 3 XTAL; a timer's TICK_SEL 0 takes it): the crystal, 40 MHz, as APB
// would be 40 MHz only while the CPU runs on the crystal and RC_FAST is not exact (about 17.5 MHz). The crystal makes 5 Hz
// (40 MHz over the divider's most, 1024, and 2^13, is 4.8 Hz; ESP-IDF's LEDC_TIMER_DIV_NUM_MAX 0x3FFFF) to 1 MHz (5 bits)
#define ESP_LEDC_CHANNELS 8
#define ESP_LEDC_CHANNELS_TEXT "8"
#define ESP_LEDC_SIGNAL0 73u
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

static inline unsigned int esp_ledc_source_hz(void)
{
    return S3_XTAL_HZ;
}

// The LEDC's clock on, through a reset (ledc_ll_enable_bus_clock, ledc_ll_enable_reset_reg), its timers on the crystal
// (APB_CLK_SEL 3), the register clock gate kept open (CLK_EN) so that a setting takes effect without a read first
static inline void esp_ledc_start(void)
{
    s3_peripheral_on(&SYSTEM_PERIP_CLK_EN0, &SYSTEM_PERIP_RST_EN0, SYSTEM_PERIP_CLK_EN0_LEDC_CLK_EN_MASK);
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

// Pulse counters (espressif_pulse_counter.h, which espressif_pwm.c compiles where this is defined): the PCNT's 4 units
// (TRM v1.8, chapter 38; 0x60017000), unit u's channel 0 the GPIO matrix's signal PCNT_SIG_CH0_IN<u>, 33 + 4u
// (gpio_sig_map.h), the matrix's constant low input 0x3c (ESP-IDF's GPIO_MATRIX_CONST_ZERO_INPUT), its clock
// SYSTEM_PERIP_CLK_EN0's PCNT_CLK_EN (bit 10) and its reset SYSTEM_PERIP_RST_EN0's PCNT_RST (bit 10: ESP-IDF's
// pcnt_ll_enable_bus_clock and pcnt_ll_reset_register for the S3)
#define ESP_PCNT_UNITS 4
#define ESP_PCNT_SIGNAL0 33u
#define ESP_PCNT_INPUT_LOW 0x3cu

static inline void esp_pcnt_clock(void)
{
    s3_peripheral_on(&SYSTEM_PERIP_CLK_EN0, &SYSTEM_PERIP_RST_EN0, SYSTEM_PERIP_CLK_EN0_PCNT_CLK_EN_MASK);
}

// Bit streams (espressif_bitstream.h, which espressif_pwm.c compiles where this is defined): the RMT's 4 TX channels,
// 0-3 (TRM pre-release v0.5, 33.1: "Channel 0 ~ 3 (TX channel) are dedicated to sending signals"; ESP-IDF v6.1.1's
// esp_hal_rmt/esp32s3/include/hal/rmt_ll.h, RMT_LL_TX_CANDIDATES_PER_INST 4), at 0x60016000 (soc/esp32s3 reg_base.h
// DR_REG_RMT_BASE), channel 0's CH0_TX_CONF0 at 0x60016020 (the SVD); channel n's output the GPIO matrix's signal
// RMT_SIG_OUT0_IDX + n, 81 to 84 (gpio_sig_map.h); the RAM at 0x60016800 (ld/esp32s3.peripherals.ld RMTMEM), 8 blocks of
// 48 words (soc_caps.h SOC_RMT_MEM_WORDS_PER_CHANNEL 48), the TX channels' the first 4. Its clock SYSTEM_PERIP_CLK_EN0's
// RMT_CLK_EN (bit 9) and its reset SYSTEM_PERIP_RST_EN0's RMT_RST (bit 9: rmt_ll_enable_bus_clock, rmt_ll_reset_register);
// the channels' clock RMT_SYS_CONF's: SCLK_SEL 3, the crystal (rmt_ll_set_group_clock_src: 1 APB, 2 RC_FAST, 3 XTAL),
// undivided (SCLK_DIV_NUM 0, DIV_A 0, DIV_B 1, as ESP-IDF sets a divider of 1), SCLK_ACTIVE: 40 MHz, 25 ns a tick,
// whatever the CPU's clock (APB is 40 MHz only while the CPU is on the crystal)
#define ESP_RMT_TX_CHANNELS 4
#define ESP_RMT_TX_CHANNELS_TEXT "4"
#define ESP_RMT_SIGNAL0 81u
#define ESP_RMT_TX_CONF0_ADDRESS RMT_CH0_TX_CONF0_ADDRESS
#define ESP_RMT_RAM 0x60016800u
#define ESP_RMT_SOURCE_MHZ 40u
#define ESP_RMT_CLOCK_TEXT "40 MHz (25 ns a tick)"
#define ESP_RMT_SHORTEST_TEXT "11 cycles of the crystal, 275 ns"

static inline void esp_rmt_start(void)
{
    s3_peripheral_on(&SYSTEM_PERIP_CLK_EN0, &SYSTEM_PERIP_RST_EN0, SYSTEM_PERIP_CLK_EN0_RMT_CLK_EN_MASK);
    RMT_SYS_CONF = RMT_SYS_CONF_SCLK_SEL(3) | RMT_SYS_CONF_SCLK_DIV_B(1) | RMT_SYS_CONF_SCLK_ACTIVE_MASK;
}

#endif
