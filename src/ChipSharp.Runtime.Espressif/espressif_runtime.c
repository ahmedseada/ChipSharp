// ChipSharp runtime for Espressif's chips (the shared peripheral layer, espressif.h): the start-up, the pins, SYSTIMER's
// count of time and the delays, the clock, the registers. The same on the ESP32-C5 and the ESP32-S3: the GPIO block and
// SYSTIMER are one design on both, register for register (their SVDs: the same registers and fields by name, at each
// chip's addresses), and what differs (how many pins and banks, how an interrupt reaches the CPU, which clock register
// turns SYSTIMER on) is the chip's header's (espressif.h lists it).
//
//   chipsharp_chip_init                start-up (called by chipsharp_start before the program, interrupts off): no
//                                      interrupt the boot left routed or enabled (the chip's esp_quiet_interrupts),
//                                      SYSTIMER's unit 0 counting and its alarms 0 and 1 ready, then interrupts on; the
//                                      CPU's clock is left as it was found
//   ChipSharp_Runtime_Pin...           ChipSharp.Hardware.Pin: the chip's GPIO pins through the GPIO matrix and the IO
//                                      MUX (Output or Input, Write, Toggle, Read; a Write before Output sets the level
//                                      it starts at; other numbers are ignored)
//   ChipSharp_Runtime_PinLow, Release, Pin.Low and Pin.Release (the GPIO block drives the pin low, or lets go and the
//   ChipSharp_Runtime_PinPulseIn       pad pulls it up), Pin.PulseIn (GPIO_IN polled, SYSTIMER's count at each edge)
//   ChipSharp_Runtime_Delay...         ChipSharp.Hardware.Timing: the core sleeps until SYSTIMER's alarm 0 (polls its
//                                      count while interrupts are off)
//   ChipSharp_Runtime_Interrupts...    ChipSharp.Hardware.Interrupts: the chip's esp_interrupts_off and _back
//   ChipSharp_Runtime_Clock...         the clock (DateTime.Now, Clock.Start) and the uptime (Stopwatch,
//                                      Environment.TickCount): SYSTIMER's 64-bit count, 16 ticks a microsecond
//   ChipSharp_Runtime_Register...      ChipSharp.Hardware.Registers: 32-bit reads and writes of any address
//
// Time does not depend on the CPU's clock. SYSTIMER counts from the crystal (the C5's PCR_SYSTIMER_FUNC_CLK_CONF selects
// it; the S3's counter has only it, the crystal over 2.5 on average: its TRM, System Timer, "Clock Source Selection"),
// 16 ticks a microsecond on both (ESP-IDF's systimer_ticks_to_us), whatever the CPU runs at: the ROM's crystal, or the
// PLL that ESP-IDF's second-stage bootloader leaves it on. So a delay, the clock and the timer event are the same
// however the program was started.

#include "chipsharp_hardware.h"
#include "espressif.h"

// ---- Start-up ----------------------------------------------------------------------------------------------------

// The count of unit 0 when the program started, so that the uptime starts at 0 (the ROM has run for a while)
static unsigned long long ticks_at_start;

// SYSTIMER: its clocks on (the chip's), unit 0 counting (it keeps counting while the core is stopped by a debugger: no
// STALL_EN of core 0; nor of core 1, which does not run on the S3 and would hold the count still if the bit were set,
// as ESP-IDF clears it for a core that does not run, esp_timer_impl_systimer.c: 0 after reset, but the boot before may
// have set it; the C5 has the bit but no core 1), alarm 0 (the delays) routed to its CPU interrupt with its interrupt on
// (it is only ever armed for a delay; alarm 1, the timer event's, is set up when a program starts it, espressif_events.c).
static void start_systimer(void)
{
    esp_systimer_clock_on();
    SYSTIMER_CONF = (SYSTIMER_CONF & ~(SYSTIMER_CONF_TIMER_UNIT0_CORE0_STALL_EN_MASK
            | SYSTIMER_CONF_TIMER_UNIT0_CORE1_STALL_EN_MASK))
        | SYSTIMER_CONF_CLK_EN_MASK | SYSTIMER_CONF_TIMER_UNIT0_WORK_EN_MASK;
    SYSTIMER_TARGET0_CONF = 0; // target mode, compared with unit 0
    SYSTIMER_TARGET1_CONF = 0;
    SYSTIMER_INT_CLR = SYSTIMER_INT_CLR_TARGET0_INT_CLR_MASK | SYSTIMER_INT_CLR_TARGET1_INT_CLR_MASK;
    SYSTIMER_INT_ENA = SYSTIMER_INT_ENA_TARGET0_INT_ENA_MASK;
    esp_route(ESP_SOURCE_SYSTIMER_TARGET0, ESP_LINE_DELAY);
    esp_enable(ESP_LINE_DELAY);
    ticks_at_start = chipsharp_esp_ticks();
}

#if __has_include("chipsharp_code_in_flash.h")
// the chip's <chip>_flash.c: a program too big for the SRAM has its code and constants in the flash, mapped through the
// cache here, before anything of the program runs
void esp_flash_start(void);
#endif

void chipsharp_chip_init(void)
{
#if __has_include("chipsharp_code_in_flash.h")
    esp_flash_start();
#endif
    esp_quiet_interrupts();
    start_systimer();
    esp_interrupts_start();
}

// ---- Pins: the GPIO matrix and the IO MUX ------------------------------------------------------------------------

// Connects the pad to the GPIO matrix (the chip's ESP_IO_MUX_GPIO function) with its input on, and the matrix's output
// to the pin's bit of GPIO_OUT (the pin is driven where GPIO_ENABLE's bit is set).
static void select_gpio(int pin)
{
    ESP_IO_MUX(pin) = (ESP_IO_MUX(pin) & ~IO_MUX_GPIO0_MCU_SEL_MASK) | IO_MUX_GPIO0_MCU_SEL(ESP_IO_MUX_GPIO)
        | IO_MUX_GPIO0_FUN_IE_MASK;
    ESP_GPIO_OUT_SEL(pin) = ESP_SIMPLE_GPIO_OUTPUT;
}

// Pin.Output: the GPIO block drives the pin at the level of its GPIO_OUT bit, which this leaves as it is, as ESP-IDF's
// gpio_set_direction does: an output keeps its level (GPIO_ENABLE's bit is never cleared on the way), and a pin made one
// drives the level last written (low from start-up), so a Write before Output sets the level it starts at.
void ChipSharp_Runtime_PinOutput(chipsharp_i32 pin)
{
    if (!esp_is_pin(pin))
    {
        return;
    }

    select_gpio(pin);
    ESP_GPIO(GPIO_ENABLE_W1TS, GPIO_ENABLE1_W1TS, pin) = ESP_GPIO_BIT(pin);
}

// Pin.Input: the GPIO block stops driving the pin and no pull is on it (IO MUX FUN_WPU and FUN_WPD cleared, whatever the
// reset left: some pads have a pull-up from reset); Read reads it.
void ChipSharp_Runtime_PinInput(chipsharp_i32 pin)
{
    if (!esp_is_pin(pin))
    {
        return;
    }

    ESP_GPIO(GPIO_ENABLE_W1TC, GPIO_ENABLE1_W1TC, pin) = ESP_GPIO_BIT(pin);
    select_gpio(pin);
    ESP_IO_MUX(pin) &= ~(IO_MUX_GPIO0_FUN_WPU_MASK | IO_MUX_GPIO0_FUN_WPD_MASK);
}

// Pin.Input(pin, pull): as PinInput, then the pad's pull-up (1) or pull-down (2); any other number leaves no pull.
void ChipSharp_Runtime_PinInputPull(chipsharp_i32 pin, chipsharp_i32 pull)
{
    ChipSharp_Runtime_PinInput(pin);
    if (!esp_is_pin(pin))
    {
        return;
    }

    if (pull == 1)
    {
        ESP_IO_MUX(pin) |= IO_MUX_GPIO0_FUN_WPU_MASK;
    }
    else if (pull == 2)
    {
        ESP_IO_MUX(pin) |= IO_MUX_GPIO0_FUN_WPD_MASK;
    }
}

// A bool arrives as an int; anything but 0 is high. GPIO_OUT's bit: an output's level at once, an input's for Output.
void ChipSharp_Runtime_PinWrite(chipsharp_i32 pin, chipsharp_i32 high)
{
    if (!esp_is_pin(pin))
    {
        return;
    }

    if (high != 0)
    {
        ESP_GPIO(GPIO_OUT_W1TS, GPIO_OUT1_W1TS, pin) = ESP_GPIO_BIT(pin);
    }
    else
    {
        ESP_GPIO(GPIO_OUT_W1TC, GPIO_OUT1_W1TC, pin) = ESP_GPIO_BIT(pin);
    }
}

// The level goes to the other one: a read and a write of GPIO_OUT, so with interrupts off (a handler may change other pins).
void ChipSharp_Runtime_PinToggle(chipsharp_i32 pin)
{
    if (!esp_is_pin(pin))
    {
        return;
    }

    unsigned int enabled = esp_interrupts_off();
    ESP_GPIO(GPIO_OUT, GPIO_OUT1, pin) = ESP_GPIO(GPIO_OUT, GPIO_OUT1, pin) ^ ESP_GPIO_BIT(pin);
    esp_interrupts_back(enabled);
}

// Returns a bool as 0 or 1.
chipsharp_i32 ChipSharp_Runtime_PinRead(chipsharp_i32 pin)
{
    if (!esp_is_pin(pin))
    {
        return 0;
    }

    return (chipsharp_i32)((ESP_GPIO(GPIO_IN, GPIO_IN1, pin) >> ESP_GPIO_SHIFT(pin)) & 1u);
}

// ---- Open drain and pulses ---------------------------------------------------------------------------------------

// Pin.Low: the latch low, the pad the GPIO matrix's with the pull-up (as Release leaves it: it costs nothing while the
// pin drives low) and the simple GPIO output, then GPIO_ENABLE's bit: the pin drives low, never high on its way.
void ChipSharp_Runtime_PinLow(chipsharp_i32 pin)
{
    if (!esp_is_pin(pin))
    {
        return;
    }

    unsigned int mask = ESP_GPIO_BIT(pin);
    ESP_GPIO(GPIO_OUT_W1TC, GPIO_OUT1_W1TC, pin) = mask;
    esp_pad(pin, 1);
    ESP_GPIO_OUT_SEL(pin) = ESP_SIMPLE_GPIO_OUTPUT;
    ESP_GPIO(GPIO_ENABLE_W1TS, GPIO_ENABLE1_W1TS, pin) = mask;
}

// Pin.Release: GPIO_ENABLE's bit cleared first (the pin lets go), then the pad the GPIO matrix's with the pull-up.
void ChipSharp_Runtime_PinRelease(chipsharp_i32 pin)
{
    if (!esp_is_pin(pin))
    {
        return;
    }

    ESP_GPIO(GPIO_ENABLE_W1TC, GPIO_ENABLE1_W1TC, pin) = ESP_GPIO_BIT(pin);
    esp_pad(pin, 1);
    ESP_GPIO_OUT_SEL(pin) = ESP_SIMPLE_GPIO_OUTPUT;
}

// Waits until the pin's bit (of GPIO_IN or GPIO_IN1) is wanted, reading it 16 times between two looks at SYSTIMER's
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
                *at = chipsharp_esp_ticks();
                return 1;
            }
        }

        if (chipsharp_esp_ticks() >= end)
        {
            return 0;
        }
    }
}

// Pin.PulseIn: three waits (the pin leaves the level, reaches it, leaves it again), each edge's count read as soon as it
// is seen, so both edges are timed alike.
chipsharp_i32 ChipSharp_Runtime_PinPulseIn(chipsharp_i32 pin, chipsharp_i32 high, chipsharp_i32 timeout)
{
    if (!esp_is_pin(pin) || timeout <= 0)
    {
        return 0;
    }

    volatile uint32_t *in = &ESP_GPIO(GPIO_IN, GPIO_IN1, pin);
    unsigned int mask = ESP_GPIO_BIT(pin);
    unsigned int level = high != 0 ? mask : 0u;
    unsigned long long end = chipsharp_esp_ticks()
        + (unsigned long long)(unsigned int)timeout * ESP_TICKS_PER_MICROSECOND;
    unsigned long long start;
    unsigned long long stop;
    if (!wait_for(in, mask, level ^ mask, end, &start) || !wait_for(in, mask, level, end, &start)
        || !wait_for(in, mask, level ^ mask, end, &stop))
    {
        return 0;
    }

    return (chipsharp_i32)((stop - start) / ESP_TICKS_PER_MICROSECOND);
}

// ---- The count of time -------------------------------------------------------------------------------------------

// SYSTIMER's unit 0, all 52 bits: UPDATE latches the count into VALUE_HI and VALUE_LO (VALID says it did), and the two
// are read with interrupts off, so that a handler's own update never changes them between the halves.
unsigned long long chipsharp_esp_ticks(void)
{
    unsigned int enabled = esp_interrupts_off();
    SYSTIMER_UNIT0_OP = SYSTIMER_UNIT0_OP_TIMER_UNIT0_UPDATE_MASK;
    while ((SYSTIMER_UNIT0_OP & SYSTIMER_UNIT0_OP_TIMER_UNIT0_VALUE_VALID_MASK) == 0)
    {
    }

    unsigned int low = SYSTIMER_UNIT0_VALUE_LO;
    unsigned int high = SYSTIMER_UNIT0_VALUE_HI;
    esp_interrupts_back(enabled);
    return ((unsigned long long)high << 32) | low;
}

// ---- Delays ------------------------------------------------------------------------------------------------------

static volatile unsigned int delay_woken;

// Alarm 0 (the delay's end): the alarm clears, and the wait that was waiting for it ends.
void ESP_HANDLER(ESP_LINE_DELAY)(void)
{
    SYSTIMER_INT_CLR = SYSTIMER_INT_CLR_TARGET0_INT_CLR_MASK;
    esp_wake(&delay_woken);
}

// Waits until the count reaches ticks: asleep until alarm 0, which is armed for it. With interrupts off
// (Interrupts.Off, or a stop in the start-up) the count is polled.
static void sleep_until(unsigned long long target)
{
    if (esp_interrupts_are_on())
    {
        delay_woken = 0;
        SYSTIMER_TARGET0_HI = (unsigned int)(target >> 32);
        SYSTIMER_TARGET0_LO = (unsigned int)target;
        esp_alarm_working(SYSTIMER_CONF_TARGET0_WORK_EN_MASK); // a comparator that starts to work takes the target it has
        SYSTIMER_COMP0_LOAD = SYSTIMER_COMP0_LOAD_TIMER_COMP0_LOAD_MASK;
        while (chipsharp_esp_ticks() < target)
        {
            esp_sleep(&delay_woken);
        }
    }
    else
    {
        while (chipsharp_esp_ticks() < target)
        {
        }
    }
}

void ChipSharp_Runtime_DelayMicroseconds(chipsharp_i32 microseconds)
{
    if (microseconds > 0)
    {
        sleep_until(chipsharp_esp_ticks() + (unsigned long long)(unsigned int)microseconds * ESP_TICKS_PER_MICROSECOND);
    }
}

void ChipSharp_Runtime_DelayMilliseconds(chipsharp_i32 milliseconds)
{
    if (milliseconds > 0)
    {
        sleep_until(chipsharp_esp_ticks()
            + (unsigned long long)(unsigned int)milliseconds * 1000u * ESP_TICKS_PER_MICROSECOND);
    }
}

// ---- The clock and the uptime ------------------------------------------------------------------------------------

// Microseconds since the program started: the count of unit 0, 16 ticks a microsecond.
static unsigned long long uptime_microseconds(void)
{
    return (chipsharp_esp_ticks() - ticks_at_start) / ESP_TICKS_PER_MICROSECOND;
}

// The software clock, in DateTime's ticks of 100 ns: the date it was given (Clock.Start), or 1 January 2000 until it is
// given one, and the uptime then. Read and written with interrupts off, so that a handler that starts the clock never
// leaves half of it for Main to read.
static long long clock_ticks = 630822816000000000LL;
static unsigned long long clock_microseconds;

// DateTime.UtcNow, DateTime.Now: the chip has no time zones, so both are the clock's date and the time since.
chipsharp_i64 ChipSharp_Runtime_ClockUtcTicks(void)
{
    unsigned int enabled = esp_interrupts_off();
    long long ticks = clock_ticks;
    unsigned long long since = uptime_microseconds() - clock_microseconds;
    esp_interrupts_back(enabled);
    return ticks + (long long)since * 10;
}

chipsharp_i64 ChipSharp_Runtime_ClockLocalTicks(void)
{
    return ChipSharp_Runtime_ClockUtcTicks();
}

// Clock.Start(date): the clock counts from date's ticks from now on.
void ChipSharp_Runtime_ClockStart(chipsharp_i64 ticks)
{
    unsigned int enabled = esp_interrupts_off();
    clock_ticks = ticks;
    clock_microseconds = uptime_microseconds();
    esp_interrupts_back(enabled);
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

// Interrupts.Off: the chip's esp_interrupts_off, which returns how they were (the ESP32-C5's mstatus.MIE, the
// ESP32-S3's PS), and Restore its esp_interrupts_back. The delays poll SYSTIMER meanwhile (above).
chipsharp_i32 ChipSharp_Runtime_InterruptsOff(void)
{
    return (chipsharp_i32)esp_interrupts_off();
}

void ChipSharp_Runtime_InterruptsRestore(chipsharp_i32 state)
{
    esp_interrupts_back((unsigned int)state);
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
