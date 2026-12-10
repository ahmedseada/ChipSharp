// ChipSharp runtime for the Espressif ESP32: what this chip needs on top of the Xtensa runtime.
//
// Freestanding: no C library, no ESP-IDF, no ROM function, and no header but ChipSharp's hardware contract
// (chipsharp_hardware.h) and the chip's registers (esp32_registers.h, which ChipSharp.Chips writes from Espressif's SVD),
// which this file and the others of the esp32 runtime implement. The facts and their sources are in targets/chip/esp32.json
// and below; esp32_chip.h says how the interrupts are routed and how the runtime waits for one.
//
//   chipsharp_chip_init                start-up (called by chipsharp_start before the program, interrupts masked): the CPU
//                                      and APB on the 40 MHz crystal and UART0 at 115200 baud on it, whoever started the
//                                      program; no interrupt source the ROM or a bootloader left routed; TIMG0's timer 0
//                                      counting from 0; then the interrupts on
//   ChipSharp_Runtime_Pin...           ChipSharp.Hardware.Pin: GPIO 0-19, 21-23, 25-27 and 32-39 through the GPIO matrix and
//                                      the IO MUX, the RTC pads' pulls through RTCIO (other numbers are ignored; 34-39 are
//                                      inputs only and have no pulls)
//   ChipSharp_Runtime_PinLow, Release, Pin.Low and Pin.Release (the GPIO drives the pin low, or lets go and the pad
//   ChipSharp_Runtime_PinPulseIn       pulls it up), Pin.PulseIn (GPIO_IN polled, timer 0's count at each edge)
//   ChipSharp_Runtime_Delay...         ChipSharp.Hardware.Timing: the core sleeps (WAITI) until TIMG0's timer 0 alarm
//                                      (polls its count while interrupts are masked)
//   ChipSharp_Runtime_Interrupts...    ChipSharp.Hardware.Interrupts: PS.INTLEVEL 3, and back as it was
//   ChipSharp_Runtime_Clock...         the clock (DateTime.Now, Clock.Start) and the uptime (Stopwatch,
//                                      Environment.TickCount): TIMG0's timer 0, 8 ticks a microsecond
//   ChipSharp_Runtime_Register...      ChipSharp.Hardware.Registers: 32-bit reads and writes of any address
//   chipsharp_before_halt              what runs before the program stops: what UART0 still holds is sent
//
// The CPU clock. Two things can start this program, and they leave the clock differently. The ROM, which loads the image
// from flash offset 0x1000 (Name.rom.bin), leaves the CPU on the crystal after a power-on reset, 40 MHz on the DevKitC
// (ESP-IDF's bootloader_clock_configure: "on power on reset, when ROM bootloader is running at 40 MHz"), and APB, which
// TIMG and the UARTs count, with it (TRM v5, Reset and Clock: APB_CLK is CPU_CLK when the CPU runs from XTAL_CLK, 80 MHz
// when from PLL_CLK). ESP-IDF's second-stage bootloader (Name.bin at 0x10000 behind it: Wokwi, a devkit with its
// factory bootloader) puts the CPU on the PLL at CPU_CLK_FREQ_MHZ_BTLD, 80 MHz (soc/esp32 soc.h; bootloader_clock_configure
// calls rtc_clk_init), with APB at 80 MHz, UART0's divider set again for 115200 at that APB (bootloader_console_init), and
// leaves it so when it jumps to the program; after a watchdog's or a software reset the ROM too may find the clock where
// a program before left it ("CPU may still be running at >80 MHZ", the same comment). So chipsharp_chip_init puts the CPU
// and APB on the crystal itself, as ESP-IDF's rtc_clk_cpu_freq_to_xtal(40, 1) does it (esp_hw_support/port/esp32/
// rtc_clk.c, release/v5.5): the divider from XTAL to CPU and APB 1 (APB_CTRL_SYSCLK_CONF's PRE_DIV_CNT 0), REF_TICK's
// divider for 1 MHz from 40 MHz (APB_CTRL_XTAL_TICK_CONF 39), the clock source the crystal (RTC_CNTL_CLK_CONF's
// SOC_CLK_SEL 0), the digital core's voltage for it (RTC_CNTL_REG's DIG_DBIAS_WAK RTC_CNTL_DBIAS_1V10, DIG_DBIAS_XTAL in
// soc/rtc.h). The PLL is left running (rtc_clk_cpu_freq_to_xtal "Does not disable the PLL"): nothing here needs it off.
// Before the switch, what UART0 still sends goes out at the speed it was sent at (bootloader_clock_configure waits the
// same way: esp_rom_output_tx_wait_idle); after it, UART0's divider is the ROM's for 115200 at 40 MHz (ESP-IDF's
// uart_ll_set_baudrate: (40000000 << 4) / 115200 = 347 and 3/16). On the ROM's own boot the writes change nothing (they
// are the values the chip resets to and the ROM leaves). The board's "clockHz" is 40000000 (Esp32Runtime.CheckClock
// takes no other).
//
// What depends on a clock: the delays, the clock and the timer event on TIMG0's timers (APB over 5, 8 ticks a
// microsecond, with APB on the crystal whatever started the program), UART0 on APB. The CPU's frequency changes only how
// fast the program runs.

#include "chipsharp_hardware.h"
#include "esp32_chip.h"

// The voltage of the digital core with the CPU on the crystal (soc/rtc.h: DIG_DBIAS_XTAL is RTC_CNTL_DBIAS_1V10, 4)
#define DIG_DBIAS_XTAL 4u

// UART0's divider for 115200 baud at APB's 40 MHz: (40000000 << 4) / 115200 = 5555, 347 and 3 sixteenths
#define UART0_DIVIDER_115200 (UART0_CLKDIV_CLKDIV(347) | UART0_CLKDIV_FRAG(3))

// ---- Start-up ----------------------------------------------------------------------------------------------------

// The CPU and APB on the crystal (above).
static void crystal_clock(void)
{
    while ((UART0_STATUS & (UART0_STATUS_TXFIFO_CNT_MASK | UART0_STATUS_ST_UTX_OUT_MASK)) != 0)
    {
    }

    APB_CTRL_SYSCLK_CONF &= ~APB_CTRL_SYSCLK_CONF_PRE_DIV_CNT_MASK;
    APB_CTRL_XTAL_TICK_CONF = 40u - 1u;
    RTC_CNTL_CLK_CONF = (RTC_CNTL_CLK_CONF & ~RTC_CNTL_CLK_CONF_SOC_CLK_SEL_MASK) | RTC_CNTL_CLK_CONF_SOC_CLK_SEL_XTAL;
    RTC_CNTL_REG = (RTC_CNTL_REG & ~RTC_CNTL_REG_DIG_DBIAS_WAK_MASK) | RTC_CNTL_REG_DIG_DBIAS_WAK(DIG_DBIAS_XTAL);
    UART0_CLKDIV = UART0_DIVIDER_115200;
}

// Nothing the ROM or a bootloader left may interrupt before the runtime says so: every source of the PRO CPU routed to
// no interrupt (the start-up has INTENABLE 0 already).
static void quiet_interrupts(void)
{
    for (unsigned int source = 0; source < ESP32_IRQ_COUNT; source++)
    {
        esp32_route(source, ESP32_CPU_NONE);
    }
}

// TIMG0's timer 0, the program's time: stopped while it is set up (its divider changes only then: TRM v5, Timer Group,
// "Timer configuration"), counting up from 0 at APB over 5, no auto-reload (an alarm would put the count back to 0),
// its alarm's interrupt the level one (the source TG0_T0_LEVEL: ESP-IDF's timer_ll_enable_alarm uses it too), routed to
// the delays' CPU interrupt and enabled (it comes only when a delay arms the alarm).
static void start_clock(void)
{
    ESP32_TIMER(0, ESP32_TIMER_CONFIG) = TIMG0_T0CONFIG_INCREASE_MASK | TIMG0_T0CONFIG_DIVIDER(ESP32_TIMER_DIVIDER);
    ESP32_TIMER(0, ESP32_TIMER_LOAD_LO) = 0;
    ESP32_TIMER(0, ESP32_TIMER_LOAD_HI) = 0;
    ESP32_TIMER(0, ESP32_TIMER_LOAD) = 1;
    ESP32_TIMER(0, ESP32_TIMER_CONFIG) |= TIMG0_T0CONFIG_EN_MASK | TIMG0_T0CONFIG_LEVEL_INT_EN_MASK;
    TIMG0_INT_CLR_TIMERS = TIMG0_INT_CLR_TIMERS_T0_INT_CLR_MASK;
    TIMG0_INT_ENA_TIMERS |= TIMG0_INT_ENA_TIMERS_T0_INT_ENA_MASK;
    esp32_route(ESP32_IRQ_TG0_T0_LEVEL, ESP32_CPU_DELAY);
    esp32_cpu_interrupt(ESP32_CPU_DELAY, 1);
}

#if __has_include("chipsharp_code_in_flash.h")
// esp32_flash.c: a program too big for the SRAM has its code and constants in the flash, mapped through the cache here
void esp32_flash_start(void);
#endif

void chipsharp_chip_init(void)
{
    crystal_clock();
#if __has_include("chipsharp_code_in_flash.h")
    esp32_flash_start();
#endif
    quiet_interrupts();
    start_clock();
    unsigned int ps;
    __asm__ volatile("rsil %0, 0" : "=r"(ps) : : "memory");
    (void)ps;
}

// The program stops (it ended, or failed): what UART0's FIFO still holds goes out first, so that a terminal shows the last
// line; the delays' interrupt is off, as nothing may wait any more (an event's handler never waits), so that only the
// program's own events can still wake the core (a simulator sees the program finished when none can).
void chipsharp_before_halt(void)
{
    while ((UART0_STATUS & (UART0_STATUS_TXFIFO_CNT_MASK | UART0_STATUS_ST_UTX_OUT_MASK)) != 0)
    {
    }

    esp32_cpu_interrupt(ESP32_CPU_DELAY, 0);
    esp32_cpu_interrupt(ESP32_CPU_CONSOLE, 0);
}

// ---- Pins: the GPIO matrix, the IO MUX and RTCIO -----------------------------------------------------------------

// The pads by GPIO number (esp32_chip.h has the fields): IO_MUX's register of each (TRM v5, IO_MUX Register Summary;
// ESP-IDF's soc/esp32 io_mux_reg.h and gpio_periph.c, GPIO_PIN_MUX_REG: not in GPIO order), and the RTC GPIO's register
// of the pads that have one, with the bits of its MUX_SEL and its pull-up (ESP-IDF's soc/esp32 rtc_io_periph.c,
// rtc_io_desc; the RTCIO registers of the SVD). The numbers the ESP32 does not have are 0: GPIO 20 (its IO_MUX register
// 0x78 is there, but gpio_periph.c: "only available on ESP32-PICO-V3 chip package", and the DevKitC's ESP32-D0WD has no
// pad for it), 24 and 28-31 (soc_caps.h SOC_GPIO_VALID_GPIO_MASK: "0~39 valid except 24, 28~31"). The RTCIO registers
// (RTC_IO_..., 0x3ff48400 + offset): TOUCH_PADn MUX_SEL 19, RUE 27 (RDE 28); PAD_DACn MUX_SEL 17, RUE 27; XTAL_32K_PAD
// X32P MUX_SEL 17, RUE 22 and X32N MUX_SEL 18, RUE 27; ADC_PAD ADC1 (GPIO 34) MUX_SEL 29, ADC2 (35) 28; SENSOR_PADS
// SENSE1-4 (GPIO 36-39) MUX_SEL 27-24; ADC_PAD and SENSOR_PADS have no pulls (rtc_io_desc's 0, the datasheet's "no
// pull-up or pull-down"). The SVD's text of MUX_SEL has it the wrong way round: ESP-IDF's rtcio_ll_function_select sets
// it for the RTC's function and clears it for the digital one.
#define PAD(iomux) { (iomux), 0, 0, 0 }
#define RTC_PAD(iomux, rtc, mux, pull) { (iomux), (rtc), (mux), (pull) }
#define NO_PAD { 0, 0, 0, 0 }
static const struct esp32_pad pads[ESP32_PIN_LIMIT] =
{
    RTC_PAD(0x44, 0x98, 19, 27), // GPIO0: TOUCH_PAD1
    PAD(0x88),                   // GPIO1: U0TXD
    RTC_PAD(0x40, 0x9c, 19, 27), // GPIO2: TOUCH_PAD2
    PAD(0x84),                   // GPIO3: U0RXD
    RTC_PAD(0x48, 0x94, 19, 27), // GPIO4: TOUCH_PAD0
    PAD(0x6c),                   // GPIO5
    PAD(0x60),                   // GPIO6: SD_CLK, the module's flash
    PAD(0x64),                   // GPIO7: SD_DATA0
    PAD(0x68),                   // GPIO8: SD_DATA1
    PAD(0x54),                   // GPIO9: SD_DATA2
    PAD(0x58),                   // GPIO10: SD_DATA3
    PAD(0x5c),                   // GPIO11: SD_CMD
    RTC_PAD(0x34, 0xa8, 19, 27), // GPIO12: MTDI, TOUCH_PAD5
    RTC_PAD(0x38, 0xa4, 19, 27), // GPIO13: MTCK, TOUCH_PAD4
    RTC_PAD(0x30, 0xac, 19, 27), // GPIO14: MTMS, TOUCH_PAD6
    RTC_PAD(0x3c, 0xa0, 19, 27), // GPIO15: MTDO, TOUCH_PAD3
    PAD(0x4c),                   // GPIO16
    PAD(0x50),                   // GPIO17
    PAD(0x70),                   // GPIO18
    PAD(0x74),                   // GPIO19
    NO_PAD,                      // GPIO20: the ESP32-PICO-V3's alone
    PAD(0x7c),                   // GPIO21
    PAD(0x80),                   // GPIO22
    PAD(0x8c),                   // GPIO23
    NO_PAD,                      // 24
    RTC_PAD(0x24, 0x84, 17, 27), // GPIO25: PAD_DAC1
    RTC_PAD(0x28, 0x88, 17, 27), // GPIO26: PAD_DAC2
    RTC_PAD(0x2c, 0xb0, 19, 27), // GPIO27: TOUCH_PAD7
    NO_PAD, NO_PAD, NO_PAD, NO_PAD, // 28-31
    RTC_PAD(0x1c, 0x8c, 17, 22), // GPIO32: 32K_XP, XTAL_32K_PAD's X32P
    RTC_PAD(0x20, 0x8c, 18, 27), // GPIO33: 32K_XN, XTAL_32K_PAD's X32N
    RTC_PAD(0x14, 0x80, 29, 0),  // GPIO34: VDET_1, ADC_PAD's ADC1
    RTC_PAD(0x18, 0x80, 28, 0),  // GPIO35: VDET_2, ADC_PAD's ADC2
    RTC_PAD(0x04, 0x7c, 27, 0),  // GPIO36: SENSOR_VP, SENSOR_PADS' SENSE1
    RTC_PAD(0x08, 0x7c, 26, 0),  // GPIO37: SENSOR_CAPP, SENSE2
    RTC_PAD(0x0c, 0x7c, 25, 0),  // GPIO38: SENSOR_CAPN, SENSE3
    RTC_PAD(0x10, 0x7c, 24, 0),  // GPIO39: SENSOR_VN, SENSE4
};

const struct esp32_pad *chipsharp_esp32_pad(chipsharp_i32 pin)
{
    if (pin < 0 || pin >= ESP32_PIN_LIMIT || pads[pin].iomux == 0)
    {
        return 0;
    }

    return &pads[pin];
}

// The pad's input on: an RTC pad given to the IO_MUX (MUX_SEL cleared: ESP-IDF's gpio_config does it with
// rtc_gpio_deinit), and IO_MUX's input enable (FUN_IE), which GPIO_IN and the pin's interrupt read through.
void chipsharp_esp32_pad_input(const struct esp32_pad *pad)
{
    if (pad->rtc != 0)
    {
        ESP32_RTCIO(pad->rtc) &= ~(1u << pad->mux);
    }

    ESP32_IO_MUX(pad->iomux) |= IO_MUX_GPIO0_FUN_IE_MASK;
}

// The pad the GPIO's, its input on: an RTC pad given to the IO_MUX (MUX_SEL cleared), its IO_MUX function the GPIO
// (gpio_ll_func_sel's PIN_FUNC_GPIO: GPIO1 and GPIO3 are UART0's TX and RX in their function 0 until then) with FUN_IE;
// and, with no_pulls, no pull on it: IO_MUX's FUN_WPU and FUN_WPD cleared, and an RTC pad's RUE and RDE, which are the
// ones that work there (ESP32 errata GPIO-3.6: "For Pads With Both GPIO and RTC_GPIO Functionality, the GPIO Pull-up and
// Pull-down Configuration Register Fields Are Nonfunctional"; ESP-IDF's gpio_pullup_dis takes rtc_gpio_pullup_dis for
// them, as soc_caps.h says: "On ESP32 those PADs which have RTC functions must set pullup/down/capability via RTC
// register"), whatever the reset left (the RTCIO registers reset with a pull-up on GPIO 0, 14 and 15 and a pull-down on
// 2, 4, 12 and 13, the SVD's reset values; the datasheet's strapping pins have GPIO 5's pull-up too). One write of each
// register.
static void select_gpio(const struct esp32_pad *pad, int no_pulls)
{
    if (pad->rtc != 0)
    {
        uint32_t rtc = 1u << pad->mux;
        if (no_pulls && pad->pull != 0)
        {
            rtc |= 3u << pad->pull;
        }

        ESP32_RTCIO(pad->rtc) &= ~rtc;
    }

    uint32_t clear = IO_MUX_GPIO0_MCU_SEL_MASK | (no_pulls ? IO_MUX_GPIO0_FUN_WPU_MASK | IO_MUX_GPIO0_FUN_WPD_MASK : 0u);
    ESP32_IO_MUX(pad->iomux) = (ESP32_IO_MUX(pad->iomux) & ~clear) | IO_MUX_GPIO0_MCU_SEL(ESP32_IO_MUX_GPIO)
        | IO_MUX_GPIO0_FUN_IE_MASK;
}

// Pin.Output: the GPIO drives the pin: the simple GPIO output (GPIO_OUT's bit, which this leaves as it is, as ESP-IDF's
// gpio_set_direction does) selected in the GPIO matrix and GPIO_ENABLE's bit set. So an output keeps its level
// (GPIO_ENABLE's bit is never cleared on the way), and a pin made one drives the level last written (low from start-up):
// a Write before Output sets the level it starts at. GPIO 34-39 have no output driver: ignored.
void ChipSharp_Runtime_PinOutput(chipsharp_i32 pin)
{
    const struct esp32_pad *pad = chipsharp_esp32_pad(pin);
    if (pad == 0 || pin >= ESP32_FIRST_INPUT_ONLY)
    {
        return;
    }

    select_gpio(pad, 0);
    ESP32_GPIO_OUT_SEL(pin) = ESP32_SIMPLE_GPIO_OUTPUT;
    ESP32_GPIO_ENABLE_SET(ESP32_BANK(pin)) = ESP32_BIT(pin);
}

// Pin.Input: the GPIO stops driving the pin (GPIO_ENABLE's bit cleared), its input on, and no pull on it. A pin a
// peripheral drove through the GPIO matrix (a PWM output, a UART's TX: esp32_bus.h) is the simple GPIO output's again,
// whose driver GPIO_ENABLE has off (a peripheral's signal has its own output enable).
void ChipSharp_Runtime_PinInput(chipsharp_i32 pin)
{
    const struct esp32_pad *pad = chipsharp_esp32_pad(pin);
    if (pad == 0)
    {
        return;
    }

    ESP32_GPIO_ENABLE_CLEAR(ESP32_BANK(pin)) = ESP32_BIT(pin);
    if (pin < ESP32_FIRST_INPUT_ONLY)
    {
        ESP32_GPIO_OUT_SEL(pin) = ESP32_SIMPLE_GPIO_OUTPUT;
    }

    select_gpio(pad, 1);
}

// Pin.Input(pin, pull): as PinInput, then the pad's pull-up (1) or pull-down (2): an RTC pad's in RTCIO (RUE, RDE), any
// other's in IO_MUX (FUN_WPU, FUN_WPD), as ESP-IDF's gpio_pullup_en and gpio_pulldown_en choose. GPIO 34-39 have none,
// and any other number leaves no pull.
void ChipSharp_Runtime_PinInputPull(chipsharp_i32 pin, chipsharp_i32 pull)
{
    ChipSharp_Runtime_PinInput(pin);
    const struct esp32_pad *pad = chipsharp_esp32_pad(pin);
    if (pad == 0 || (pull != 1 && pull != 2))
    {
        return;
    }

    if (pad->rtc != 0)
    {
        if (pad->pull != 0)
        {
            ESP32_RTCIO(pad->rtc) |= 1u << (pad->pull + (pull == 2 ? 1u : 0u));
        }
    }
    else
    {
        ESP32_IO_MUX(pad->iomux) |= pull == 1 ? IO_MUX_GPIO0_FUN_WPU_MASK : IO_MUX_GPIO0_FUN_WPD_MASK;
    }
}

// A bool arrives as an int; anything but 0 is high. GPIO_OUT's bit: an output's level at once, an input's for Output.
void ChipSharp_Runtime_PinWrite(chipsharp_i32 pin, chipsharp_i32 high)
{
    if (chipsharp_esp32_pad(pin) == 0)
    {
        return;
    }

    if (high != 0)
    {
        ESP32_GPIO_OUT_SET(ESP32_BANK(pin)) = ESP32_BIT(pin);
    }
    else
    {
        ESP32_GPIO_OUT_CLEAR(ESP32_BANK(pin)) = ESP32_BIT(pin);
    }
}

// The level goes to the other one: a read and a write of GPIO_OUT, so with interrupts masked (a handler may change other
// pins).
void ChipSharp_Runtime_PinToggle(chipsharp_i32 pin)
{
    if (chipsharp_esp32_pad(pin) == 0)
    {
        return;
    }

    unsigned int ps = esp32_interrupts_off();
    ESP32_GPIO_OUT(ESP32_BANK(pin)) ^= ESP32_BIT(pin);
    esp32_interrupts_back(ps);
}

// Returns a bool as 0 or 1: the pad's level (GPIO_IN, where its input is on).
chipsharp_i32 ChipSharp_Runtime_PinRead(chipsharp_i32 pin)
{
    if (chipsharp_esp32_pad(pin) == 0)
    {
        return 0;
    }

    return (chipsharp_i32)((ESP32_GPIO_IN(ESP32_BANK(pin)) >> ((unsigned int)pin & 31u)) & 1u);
}

// ---- Open drain and pulses ---------------------------------------------------------------------------------------

// Pin.Low: as PinWrite low then PinOutput (the latch low, the pad the GPIO's with its pulls as they were, the simple
// GPIO output, then GPIO_ENABLE's bit). GPIO 34-39 have no output driver: ignored.
void ChipSharp_Runtime_PinLow(chipsharp_i32 pin)
{
    const struct esp32_pad *pad = chipsharp_esp32_pad(pin);
    if (pad == 0 || pin >= ESP32_FIRST_INPUT_ONLY)
    {
        return;
    }

    unsigned int bank = ESP32_BANK(pin);
    unsigned int bit = ESP32_BIT(pin);
    ESP32_GPIO_OUT_CLEAR(bank) = bit;
    select_gpio(pad, 0);
    ESP32_GPIO_OUT_SEL(pin) = ESP32_SIMPLE_GPIO_OUTPUT;
    ESP32_GPIO_ENABLE_SET(bank) = bit;
}

// Pin.Release: GPIO_ENABLE's bit cleared first (the pin lets go), then the pad the GPIO's with the pull-up only: an RTC
// pad's in RTCIO (RUE), any other's in IO_MUX (FUN_WPU), as PinInputPull. GPIO 34-39 have no pulls: an input.
void ChipSharp_Runtime_PinRelease(chipsharp_i32 pin)
{
    const struct esp32_pad *pad = chipsharp_esp32_pad(pin);
    if (pad == 0)
    {
        return;
    }

    ESP32_GPIO_ENABLE_CLEAR(ESP32_BANK(pin)) = ESP32_BIT(pin);
    if (pin < ESP32_FIRST_INPUT_ONLY)
    {
        ESP32_GPIO_OUT_SEL(pin) = ESP32_SIMPLE_GPIO_OUTPUT;
    }

    select_gpio(pad, 1);
    if (pad->rtc != 0)
    {
        if (pad->pull != 0)
        {
            ESP32_RTCIO(pad->rtc) |= 1u << pad->pull;
        }
    }
    else
    {
        ESP32_IO_MUX(pad->iomux) |= IO_MUX_GPIO0_FUN_WPU_MASK;
    }
}

// Waits until the pin's bit of GPIO_IN (or GPIO_IN1) is wanted, reading it 16 times between two looks at timer 0's
// count, which takes longer (its latch): 1, and the count when the bit was seen, in *at; 0 when the count reached end
// first.
static int wait_for(volatile uint32_t *in, unsigned int mask, unsigned int wanted, unsigned long long end,
    unsigned long long *at)
{
    for (;;)
    {
        for (unsigned int i = 0; i < 16u; i++)
        {
            if ((*in & mask) == wanted)
            {
                *at = chipsharp_esp32_count(0);
                return 1;
            }
        }

        if (chipsharp_esp32_count(0) >= end)
        {
            return 0;
        }
    }
}

// Pin.PulseIn: three waits (the pin leaves the level, reaches it, leaves it again), each edge's count read as soon as it
// is seen, so both edges are timed alike.
chipsharp_i32 ChipSharp_Runtime_PinPulseIn(chipsharp_i32 pin, chipsharp_i32 high, chipsharp_i32 timeout)
{
    if (chipsharp_esp32_pad(pin) == 0 || timeout <= 0)
    {
        return 0;
    }

    volatile uint32_t *in = &ESP32_GPIO_IN(ESP32_BANK(pin));
    unsigned int mask = ESP32_BIT(pin);
    unsigned int level = high != 0 ? mask : 0u;
    unsigned long long end = chipsharp_esp32_count(0)
        + (unsigned long long)(unsigned int)timeout * ESP32_TICKS_PER_MICROSECOND;
    unsigned long long start;
    unsigned long long stop;
    if (!wait_for(in, mask, level ^ mask, end, &start) || !wait_for(in, mask, level, end, &start)
        || !wait_for(in, mask, level ^ mask, end, &stop))
    {
        return 0;
    }

    return (chipsharp_i32)((stop - start) / ESP32_TICKS_PER_MICROSECOND);
}

// ---- The count of time -------------------------------------------------------------------------------------------

// TIMG0's timer t, all 64 bits. A write of TxUPDATE latches the count into TxLO and TxHI, which takes a moment: the timer
// counts in another clock domain and has no bit to say the latch is done, so TxLO is read until it is not what it was
// before the write, or for as many reads as the divider (ESP-IDF's esp_timer_impl_get_counter_reg, esp_timer/src/
// esp_timer_impl_lac.c, does both). With interrupts masked, so that a handler's own latch never comes in between.
__attribute__((noinline)) unsigned long long chipsharp_esp32_count(unsigned int timer)
{
    unsigned int ps = esp32_interrupts_off();
    unsigned int before = ESP32_TIMER(timer, ESP32_TIMER_LO);
    ESP32_TIMER(timer, ESP32_TIMER_UPDATE) = 1;
    unsigned int low = ESP32_TIMER(timer, ESP32_TIMER_LO);
    for (unsigned int wait = 0; low == before && wait < ESP32_TIMER_DIVIDER; wait++)
    {
        low = ESP32_TIMER(timer, ESP32_TIMER_LO);
    }

    unsigned int high = ESP32_TIMER(timer, ESP32_TIMER_HI);
    esp32_interrupts_back(ps);
    return ((unsigned long long)high << 32) | low;
}

// TIMG0's timer t's alarm at target. The ESP32's comparator may not fire for a target the count has passed already
// (ESP-IDF's esp_timer_impl_set_alarm_id, esp_timer_impl_lac.c: "new alarm is less than the counter and the interrupt
// flag is not set", it then sets the alarm further ahead and tries again), so the alarm is set (ALARM_EN cleared while
// the target is written, then set: it is cleared by the alarm itself too) and the count read after it: an alarm still
// ahead of the count, or one that has come already (INT_RAW), is done; else it is set again 2 microseconds from now,
// then 4, ... With interrupts masked, or in the alarm's own handler (the timer's registers are the delays' and the timer
// event's).
__attribute__((noinline)) void chipsharp_esp32_alarm(unsigned int timer, unsigned long long target)
{
    unsigned long long alarm = target;
    unsigned long long margin = 2u * ESP32_TICKS_PER_MICROSECOND;
    for (;;)
    {
        ESP32_TIMER(timer, ESP32_TIMER_CONFIG) &= ~TIMG0_T0CONFIG_ALARM_EN_MASK;
        ESP32_TIMER(timer, ESP32_TIMER_ALARM_LO) = (unsigned int)alarm;
        ESP32_TIMER(timer, ESP32_TIMER_ALARM_HI) = (unsigned int)(alarm >> 32);
        ESP32_TIMER(timer, ESP32_TIMER_CONFIG) |= TIMG0_T0CONFIG_ALARM_EN_MASK;
        unsigned long long now = chipsharp_esp32_count(timer);
        if ((long long)(alarm - now) > 0 || (TIMG0_INT_RAW_TIMERS & (1u << timer)) != 0)
        {
            return;
        }

        alarm = now + margin;
        margin *= 2u;
    }
}

// ---- Delays ------------------------------------------------------------------------------------------------------

static volatile unsigned int delay_woken;

// The runtime's handler of the GPIO's interrupt (esp32_interrupts.c's), set by the first Pin.Watch: the dispatch names
// chipsharp_isr_irq9 in every program, so the handler itself is only reached through this pointer, and a program that
// watches no pin has none of its code. The source is routed only after the pointer is set.
void (*chipsharp_esp32_gpio_handler)(void);

void chipsharp_isr_irq9(void)
{
    chipsharp_esp32_gpio_handler();
}

// Timer 0's alarm (the delay's end): the interrupt is cleared, and the wait for it ends.
void chipsharp_isr_irq2(void)
{
    TIMG0_INT_CLR_TIMERS = TIMG0_INT_CLR_TIMERS_T0_INT_CLR_MASK;
    delay_woken = 1;
}

// Timer 0's alarm armed for target, its interrupt from before cleared, with interrupts masked.
static void arm_delay(unsigned long long target)
{
    unsigned int ps = esp32_interrupts_off();
    delay_woken = 0;
    TIMG0_INT_CLR_TIMERS = TIMG0_INT_CLR_TIMERS_T0_INT_CLR_MASK;
    chipsharp_esp32_alarm(0, target);
    esp32_interrupts_back(ps);
}

// Waits until timer 0's count reaches target: asleep (WAITI) until its alarm, which is armed for it; another interrupt
// that wakes the core sends it back to sleep, and an alarm that came with the count not there yet (it never should) is
// armed again. With interrupts masked (Interrupts.Off, or a stop in the start-up) the count is polled.
static void sleep_until(unsigned long long target)
{
    if (!esp32_interrupts_on())
    {
        while (chipsharp_esp32_count(0) < target)
        {
        }

        return;
    }

    arm_delay(target);
    while (chipsharp_esp32_count(0) < target)
    {
        if (delay_woken != 0)
        {
            arm_delay(target);
        }

        esp32_sleep(&delay_woken);
    }
}

void ChipSharp_Runtime_DelayMicroseconds(chipsharp_i32 microseconds)
{
    if (microseconds > 0)
    {
        sleep_until(chipsharp_esp32_count(0) + (unsigned long long)(unsigned int)microseconds * ESP32_TICKS_PER_MICROSECOND);
    }
}

void ChipSharp_Runtime_DelayMilliseconds(chipsharp_i32 milliseconds)
{
    if (milliseconds > 0)
    {
        sleep_until(chipsharp_esp32_count(0)
            + (unsigned long long)(unsigned int)milliseconds * 1000u * ESP32_TICKS_PER_MICROSECOND);
    }
}

// ---- The clock and the uptime ------------------------------------------------------------------------------------

// Microseconds since the program started: timer 0's count, which chipsharp_chip_init started at 0, 8 ticks a microsecond.
static unsigned long long uptime_microseconds(void)
{
    return chipsharp_esp32_count(0) / ESP32_TICKS_PER_MICROSECOND;
}

// The software clock, in DateTime's ticks of 100 ns: the date it was given (Clock.Start), or 1 January 2000 until it is
// given one, and the uptime then. Read and written with interrupts masked, so that a handler that starts the clock never
// leaves half of it for Main to read.
static long long clock_ticks = 630822816000000000LL;
static unsigned long long clock_microseconds;

// DateTime.UtcNow, DateTime.Now: the chip has no time zones, so both are the clock's date and the time since.
chipsharp_i64 ChipSharp_Runtime_ClockUtcTicks(void)
{
    unsigned int ps = esp32_interrupts_off();
    long long ticks = clock_ticks;
    unsigned long long since = uptime_microseconds() - clock_microseconds;
    esp32_interrupts_back(ps);
    return ticks + (long long)since * 10;
}

chipsharp_i64 ChipSharp_Runtime_ClockLocalTicks(void)
{
    return ChipSharp_Runtime_ClockUtcTicks();
}

// Clock.Start(date): the clock counts from date's ticks from now on.
void ChipSharp_Runtime_ClockStart(chipsharp_i64 ticks)
{
    unsigned int ps = esp32_interrupts_off();
    clock_ticks = ticks;
    clock_microseconds = uptime_microseconds();
    esp32_interrupts_back(ps);
}

// Stopwatch.GetTimestamp, in microseconds since start-up; Stopwatch.Frequency is 1,000,000.
chipsharp_i64 ChipSharp_Runtime_ClockTimestamp(void)
{
    return (chipsharp_i64)uptime_microseconds();
}

chipsharp_i64 ChipSharp_Runtime_ClockFrequency(void)
{
    return 1000000;
}

// Stopwatch.GetElapsedTime: 10 ticks of 100 ns a microsecond, exactly what .NET's double arithmetic gives.
chipsharp_i64 ChipSharp_Runtime_ClockElapsedTicks(chipsharp_i64 start, chipsharp_i64 end)
{
    return (end - start) * 10;
}

// Environment.TickCount64: milliseconds since start-up.
chipsharp_i64 ChipSharp_Runtime_ClockTickCount64(void)
{
    return (chipsharp_i64)(uptime_microseconds() / 1000u);
}

// ---- Interrupts off ----------------------------------------------------------------------------------------------

// Interrupts.Off: PS as it was, with the level-1 interrupts masked (PS.INTLEVEL 3, esp32_interrupts_off); Restore puts
// PS back. The delays poll timer 0 meanwhile (above).
chipsharp_i32 ChipSharp_Runtime_InterruptsOff(void)
{
    return (chipsharp_i32)esp32_interrupts_off();
}

void ChipSharp_Runtime_InterruptsRestore(chipsharp_i32 state)
{
    esp32_interrupts_back((unsigned int)state);
}

// ---- Registers ---------------------------------------------------------------------------------------------------

chipsharp_u32 ChipSharp_Runtime_RegisterRead(chipsharp_u32 address)
{
    return *(volatile chipsharp_u32 *)(__UINTPTR_TYPE__)address;
}

void ChipSharp_Runtime_RegisterWrite(chipsharp_u32 address, chipsharp_u32 value)
{
    *(volatile chipsharp_u32 *)(__UINTPTR_TYPE__)address = value;
}
