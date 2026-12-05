// ChipSharp runtime for the Espressif ESP8266: what this chip needs on top of the xtensa-call0 runtime.
//
// Freestanding: no C library, no SDK, and no header but ChipSharp's hardware contract (chipsharp_hardware.h) and the
// chip's registers (esp8266_chip.h, from the SDKs' headers, each named there). The facts and their sources are in
// targets/chip/esp8266.json and below. Not yet tried on a real board.
//
//   chipsharp_chip_init                start-up (called by chipsharp_start before the program, interrupts masked): UART0 at
//                                      115200 baud at the bus's 52 MHz, CCOUNT from 0 and CCOMPARE0's interrupt on, then
//                                      the interrupts on
//   ChipSharp_Runtime_Pin...           ChipSharp.Hardware.Pin: GPIO0-5, 9, 10 and 12-15 through the GPIO and the IO MUX,
//                                      GPIO16 through the RTC's registers (6-8 and 11 are the module's flash's, and every
//                                      other number, ignored)
//   ChipSharp_Runtime_PinLow, Release, Pin.Low and Pin.Release (the GPIO drives the pin low, or lets go and the pad's
//   ChipSharp_Runtime_PinPulseIn       pull-up holds it high), Pin.PulseIn (GPIO_IN polled, CCOUNT at each edge)
//   ChipSharp_Runtime_Delay...         ChipSharp.Hardware.Timing: the core sleeps (WAITI) until CCOMPARE0 comes at the
//                                      delay's end (CCOUNT polled for a short one, and while interrupts are masked)
//   ChipSharp_Runtime_Interrupts...    ChipSharp.Hardware.Interrupts: PS.INTLEVEL 1, and back as it was
//   ChipSharp_Runtime_Clock...         the clock (DateTime.Now, Clock.Start) and the uptime (Stopwatch,
//                                      Environment.TickCount): CCOUNT, 52 cycles a microsecond, made 64 bits
//   ChipSharp_Runtime_Register...      ChipSharp.Hardware.Registers: 32-bit reads and writes of any address
//   chipsharp_before_halt              what runs before the program stops: what UART0 still holds is sent
//
// The count of time. CCOUNT, the core's count of its cycles (the Xtensa ISA's timer option, XCHAL_HAVE_CCOUNT), counts at
// the CPU's 52 MHz (esp8266_boot.S keeps the CPU at the bus's clock), so 52 a microsecond, and goes round every 2^32 of
// them, 82.6 seconds. The runtime makes it 64 bits: each look compares it with the last look, and one smaller is the next
// round. That needs a look at least once a round, which CCOMPARE0's interrupt (CPU interrupt 6, XCHAL_TIMER0_INTERRUPT)
// gives: it is set for the soonest of half a round from now, a delay's end and the timer event's next time
// (chipsharp_esp8266_arm), and its handler looks. CCOMPARE0 matches CCOUNT exactly (the ISA: the interrupt comes "when
// CCOUNT equals CCOMPAREn"), so a time already past would wait a whole round: the runtime sets it a margin ahead, and again
// further when CCOUNT has passed it by the time it is written. Writing CCOMPARE0 clears its interrupt.

#include "chipsharp_hardware.h"
#include "esp8266_chip.h"

// UART0's divider for 115200 baud at the bus's 52 MHz: 52000000 / 115200 = 451.4, 451 (0.09 % fast)
#define UART0_DIVIDER_115200 451u

// The cycles CCOMPARE0 is set ahead of CCOUNT at least: what the few instructions between reading CCOUNT and writing
// CCOMPARE0 take, with room to spare
#define ARM_MARGIN 256u

// A little under half a round of CCOUNT (41 s): the longest CCOMPARE0's next look at the count may be from now, so that
// the check of a time written (by the sign of its distance from CCOUNT) is never ambiguous
#define HALF_ROUND 0x7fff0000ull

// A delay shorter than this many cycles (40 microseconds) waits polling: an interrupt's entry and return take some 200
#define SHORT_DELAY (40u * ESP8266_TICKS_PER_MICROSECOND)

// ---- Start-up ----------------------------------------------------------------------------------------------------

// The UART's speed changed once what it still sends has gone: the FIFO empty, then a character's time (ten bits at the
// divider it was sent at, which is the cycles of a bit) for the last one in the shift register.
void chipsharp_esp8266_uart_speed(unsigned int divider)
{
    while (ESP8266_UART_TX_COUNT(ESP8266_UART0_STATUS) != 0)
    {
    }

    unsigned int bit = ESP8266_UART0_CLKDIV & 0xfffffu;
    uint32_t start = esp8266_ccount();
    while (esp8266_ccount() - start < 11u * bit)
    {
    }

    ESP8266_UART0_CLKDIV = divider;
}

void chipsharp_chip_init(void)
{
    // UART0 at 115200 baud, 8N1, on its IO MUX pins (the ROM's set-up, with the divider for the bus's 52 MHz)
    chipsharp_esp8266_uart_speed(UART0_DIVIDER_115200);
    ESP8266_UART0_CONF0 = ESP8266_UART_8N1;
    // the count from 0, and CCOMPARE0's interrupt on (it comes at once only when the timer or a delay asks)
    __asm__ volatile("wsr %0, CCOUNT\n\trsync" : : "r"(0u) : "memory");
    chipsharp_esp8266_arm();
    esp8266_cpu_interrupt(ESP8266_CPU_CLOCK, 1);
    unsigned int ps;
    __asm__ volatile("rsil %0, 0" : "=r"(ps) : : "memory");
    (void)ps;
}

// The program stops (it ended, or failed): what UART0's FIFO still holds goes out first, so that a terminal shows the
// last line; then CCOMPARE0's interrupt off unless an event may still come (the timer event, a watched pin or port, whose
// handlers may read the clock), and the console's input off unless a port is watched: so that a simulator sees the
// program finished when nothing is left to wake the core.
void chipsharp_before_halt(void)
{
    chipsharp_esp8266_uart_speed(ESP8266_UART0_CLKDIV & 0xfffffu);
    if (chipsharp_esp8266_timer_next == 0 && !chipsharp_esp8266_pins_watched && !chipsharp_esp8266_uart_watched)
    {
        esp8266_cpu_interrupt(ESP8266_CPU_CLOCK, 0);
    }

    if (!chipsharp_esp8266_uart_watched)
    {
        esp8266_cpu_interrupt(ESP8266_CPU_UART, 0);
    }
}

// ---- Pins ---------------------------------------------------------------------------------------------------------

// The pads' IO MUX registers by GPIO number (pin_mux_register.h, PERIPHS_IO_MUX_*_U), and the GPIO's function on each
// (FUNC_GPIO0 0, FUNC_GPIO1 3, FUNC_GPIO2 0, FUNC_GPIO3 3, FUNC_GPIO4 0, FUNC_GPIO5 0, FUNC_GPIO9 3, FUNC_GPIO10 3,
// FUNC_GPIO12-15 3). GPIO6-8 and 11 (SD_CLK, SD_DATA0, SD_DATA1, SD_CMD) have no GPIO function the headers name, and are
// the flash's the program runs from: 0, no pin.
static const unsigned char iomux[16] =
    { 0x34, 0x18, 0x38, 0x14, 0x3c, 0x40, 0, 0, 0, 0x28, 0x2c, 0, 0x04, 0x08, 0x0c, 0x10 };
static const unsigned char gpio_function[16] = { 0, 3, 0, 3, 0, 0, 0, 0, 0, 3, 3, 0, 3, 3, 3, 3 };

unsigned int chipsharp_esp8266_iomux(chipsharp_i32 pin)
{
    return pin >= 0 && pin < 16 ? iomux[pin] : 0u;
}

void chipsharp_esp8266_select_gpio(chipsharp_i32 pin)
{
    unsigned int offset = iomux[pin];
    ESP8266_IO_MUX(offset) = (ESP8266_IO_MUX(offset) & ~ESP8266_IO_MUX_FUNCTION_MASK)
        | ESP8266_IO_MUX_FUNCTION(gpio_function[pin]);
    ESP8266_GPIO_PIN(pin) &= ~(ESP8266_GPIO_PIN_DRIVER | 1u);
}

// GPIO16's pad given to the RTC's GPIO (the RTOS SDK's gpio_set_direction: PAD_XPD_DCDC_CONF's mux 1, RTC_GPIO_CONF's
// bit 0 cleared), its output on or off.
static void rtc_pin(int output)
{
    ESP8266_PAD_XPD_DCDC_CONF = (ESP8266_PAD_XPD_DCDC_CONF & ~ESP8266_RTC_PAD_MUX_MASK) | 1u;
    ESP8266_RTC_GPIO_CONF &= ~1u;
    if (output)
    {
        ESP8266_RTC_GPIO_ENABLE |= 1u;
    }
    else
    {
        ESP8266_RTC_GPIO_ENABLE &= ~1u;
    }
}

// Pin.Output: the GPIO drives the pin push-pull at GPIO_OUT's level, which this leaves as it is (a Write before Output
// sets the level it starts at; low from reset).
void ChipSharp_Runtime_PinOutput(chipsharp_i32 pin)
{
    if (pin == ESP8266_RTC_PIN)
    {
        rtc_pin(1);
        return;
    }

    if (chipsharp_esp8266_iomux(pin) == 0)
    {
        return;
    }

    chipsharp_esp8266_select_gpio(pin);
    ESP8266_GPIO_ENABLE_W1TS = 1u << pin;
}

// Pin.Input: the GPIO stops driving the pin, and no pull on it (IO MUX's pull-up off; GPIO16's pull-down off).
void ChipSharp_Runtime_PinInput(chipsharp_i32 pin)
{
    if (pin == ESP8266_RTC_PIN)
    {
        rtc_pin(0);
        ESP8266_PAD_XPD_DCDC_CONF &= ~ESP8266_RTC_PAD_PULLDOWN;
        return;
    }

    unsigned int offset = chipsharp_esp8266_iomux(pin);
    if (offset == 0)
    {
        return;
    }

    ESP8266_GPIO_ENABLE_W1TC = 1u << pin;
    chipsharp_esp8266_select_gpio(pin);
    ESP8266_IO_MUX(offset) &= ~ESP8266_IO_MUX_PULLUP;
}

// Pin.Input(pin, pull): as PinInput, then the pad's pull: GPIO0-15 have a pull-up only (IO MUX bit 7), GPIO16 a pull-down
// only (PAD_XPD_DCDC_CONF bit 3: the RTOS SDK's gpio_pulldown_en takes GPIO16 alone); any other pull leaves none.
void ChipSharp_Runtime_PinInputPull(chipsharp_i32 pin, chipsharp_i32 pull)
{
    ChipSharp_Runtime_PinInput(pin);
    if (pin == ESP8266_RTC_PIN)
    {
        if (pull == 2)
        {
            ESP8266_PAD_XPD_DCDC_CONF |= ESP8266_RTC_PAD_PULLDOWN;
        }

        return;
    }

    unsigned int offset = chipsharp_esp8266_iomux(pin);
    if (offset != 0 && pull == 1)
    {
        ESP8266_IO_MUX(offset) |= ESP8266_IO_MUX_PULLUP;
    }
}

// A bool arrives as an int; anything but 0 is high. GPIO_OUT's bit (W1TS, W1TC: one bit, no read): an output's level at
// once, an input's for Output.
void ChipSharp_Runtime_PinWrite(chipsharp_i32 pin, chipsharp_i32 high)
{
    if (pin == ESP8266_RTC_PIN)
    {
        unsigned int ps = esp8266_interrupts_off();
        ESP8266_RTC_GPIO_OUT = high != 0 ? ESP8266_RTC_GPIO_OUT | 1u : ESP8266_RTC_GPIO_OUT & ~1u;
        esp8266_interrupts_back(ps);
        return;
    }

    if (chipsharp_esp8266_iomux(pin) == 0)
    {
        return;
    }

    if (high != 0)
    {
        ESP8266_GPIO_OUT_W1TS = 1u << pin;
    }
    else
    {
        ESP8266_GPIO_OUT_W1TC = 1u << pin;
    }
}

// The level goes to the other one: a read of GPIO_OUT and a write of W1TS or W1TC, with interrupts masked (a handler may
// toggle the same pin).
void ChipSharp_Runtime_PinToggle(chipsharp_i32 pin)
{
    if (pin == ESP8266_RTC_PIN)
    {
        unsigned int ps = esp8266_interrupts_off();
        ESP8266_RTC_GPIO_OUT ^= 1u;
        esp8266_interrupts_back(ps);
        return;
    }

    if (chipsharp_esp8266_iomux(pin) == 0)
    {
        return;
    }

    unsigned int bit = 1u << pin;
    unsigned int ps = esp8266_interrupts_off();
    if ((ESP8266_GPIO_OUT & bit) != 0)
    {
        ESP8266_GPIO_OUT_W1TC = bit;
    }
    else
    {
        ESP8266_GPIO_OUT_W1TS = bit;
    }

    esp8266_interrupts_back(ps);
}

// Returns a bool as 0 or 1: the pad's level (GPIO_IN; GPIO16's RTC_GPIO_IN_DATA).
chipsharp_i32 ChipSharp_Runtime_PinRead(chipsharp_i32 pin)
{
    if (pin == ESP8266_RTC_PIN)
    {
        return (chipsharp_i32)(ESP8266_RTC_GPIO_IN & 1u);
    }

    if (chipsharp_esp8266_iomux(pin) == 0)
    {
        return 0;
    }

    return (chipsharp_i32)((ESP8266_GPIO_IN >> (unsigned int)pin) & 1u);
}

// ---- Open drain and pulses ---------------------------------------------------------------------------------------

// Pin.Low: as PinWrite low then PinOutput (the latch low, then the driver on).
void ChipSharp_Runtime_PinLow(chipsharp_i32 pin)
{
    if (pin == ESP8266_RTC_PIN)
    {
        ChipSharp_Runtime_PinWrite(pin, 0);
        rtc_pin(1);
        return;
    }

    if (chipsharp_esp8266_iomux(pin) == 0)
    {
        return;
    }

    unsigned int bit = 1u << pin;
    ESP8266_GPIO_OUT_W1TC = bit;
    chipsharp_esp8266_select_gpio(pin);
    ESP8266_GPIO_ENABLE_W1TS = bit;
}

// Pin.Release: the driver off first (the pin lets go), then the pad's pull-up. GPIO16 has none: an input.
void ChipSharp_Runtime_PinRelease(chipsharp_i32 pin)
{
    ChipSharp_Runtime_PinInputPull(pin, 1);
}

// Waits until the pin's level is wanted (reading it 16 times between two looks at the count, which takes longer): 1, and
// the count when it was seen, in *at; 0 when the count reached end first.
static int wait_for(chipsharp_i32 pin, unsigned int wanted, unsigned long long end, unsigned long long *at)
{
    for (;;)
    {
        for (unsigned int i = 0; i < 16u; i++)
        {
            if ((unsigned int)ChipSharp_Runtime_PinRead(pin) == wanted)
            {
                *at = chipsharp_esp8266_count();
                return 1;
            }
        }

        if (chipsharp_esp8266_count() >= end)
        {
            return 0;
        }
    }
}

// Pin.PulseIn: three waits (the pin leaves the level, reaches it, leaves it again), each edge's count read as soon as it is
// seen, so both edges are timed alike.
chipsharp_i32 ChipSharp_Runtime_PinPulseIn(chipsharp_i32 pin, chipsharp_i32 high, chipsharp_i32 timeout)
{
    if ((pin != ESP8266_RTC_PIN && chipsharp_esp8266_iomux(pin) == 0) || timeout <= 0)
    {
        return 0;
    }

    unsigned int level = high != 0 ? 1u : 0u;
    unsigned long long end = chipsharp_esp8266_count()
        + (unsigned long long)(unsigned int)timeout * ESP8266_TICKS_PER_MICROSECOND;
    unsigned long long start;
    unsigned long long stop;
    if (!wait_for(pin, level ^ 1u, end, &start) || !wait_for(pin, level, end, &start) || !wait_for(pin, level ^ 1u, end, &stop))
    {
        return 0;
    }

    return (chipsharp_i32)((stop - start) / ESP8266_TICKS_PER_MICROSECOND);
}

// ---- The count of time -------------------------------------------------------------------------------------------

static uint32_t count_high; // the rounds CCOUNT has gone
static uint32_t count_low;  // CCOUNT at the last look

__attribute__((noinline)) unsigned long long chipsharp_esp8266_count(void)
{
    unsigned int ps = esp8266_interrupts_off();
    uint32_t low = esp8266_ccount();
    if (low < count_low)
    {
        count_high++;
    }

    count_low = low;
    unsigned long long value = ((unsigned long long)count_high << 32) | low;
    esp8266_interrupts_back(ps);
    return value;
}

// A delay's end (0: none), and whether CCOMPARE0's interrupt has come at it
static unsigned long long delay_end;
static volatile unsigned int delay_woken;

void chipsharp_esp8266_arm(void)
{
    unsigned int ps = esp8266_interrupts_off();
    unsigned long long target = chipsharp_esp8266_count() + HALF_ROUND;
    if (delay_end != 0 && delay_end < target)
    {
        target = delay_end;
    }

    if (chipsharp_esp8266_timer_next != 0 && chipsharp_esp8266_timer_next < target)
    {
        target = chipsharp_esp8266_timer_next;
    }

    for (;;)
    {
        unsigned long long soonest = chipsharp_esp8266_count() + ARM_MARGIN;
        if (target < soonest)
        {
            target = soonest;
        }

        __asm__ volatile("wsr %0, CCOMPARE0\n\trsync" : : "r"((uint32_t)target) : "memory");
        if ((int)((uint32_t)target - esp8266_ccount()) > 0)
        {
            break;
        }

        target = chipsharp_esp8266_count() + 2u * ARM_MARGIN;
    }

    esp8266_interrupts_back(ps);
}

// CCOMPARE0's interrupt: the count looked at (a round not missed), a delay that has reached its end woken, the timer event
// run when its time has come, and CCOMPARE0 set for what comes next (which clears the interrupt).
void chipsharp_isr_irq6(void)
{
    unsigned long long now = chipsharp_esp8266_count();
    if (delay_end != 0 && now >= delay_end)
    {
        delay_woken = 1;
    }

    if (chipsharp_esp8266_timer_next != 0 && now >= chipsharp_esp8266_timer_next)
    {
        chipsharp_esp8266_timer_due();
    }

    chipsharp_esp8266_arm();
}

// ---- Delays ------------------------------------------------------------------------------------------------------

// Waits until the count reaches target: asleep (WAITI) until CCOMPARE0 comes at it; another interrupt that wakes the core
// sends it back to sleep. A short wait, or one with interrupts masked (Interrupts.Off, or a stop in the start-up), polls.
static void sleep_until(unsigned long long target)
{
    unsigned long long now = chipsharp_esp8266_count();
    if (!esp8266_interrupts_on() || target <= now + SHORT_DELAY)
    {
        while (chipsharp_esp8266_count() < target)
        {
        }

        return;
    }

    unsigned int ps = esp8266_interrupts_off();
    delay_end = target;
    delay_woken = 0;
    chipsharp_esp8266_arm();
    esp8266_interrupts_back(ps);
    while (chipsharp_esp8266_count() < target)
    {
        esp8266_sleep(&delay_woken);
    }

    ps = esp8266_interrupts_off();
    delay_end = 0;
    esp8266_interrupts_back(ps);
}

void ChipSharp_Runtime_DelayMicroseconds(chipsharp_i32 microseconds)
{
    if (microseconds > 0)
    {
        sleep_until(chipsharp_esp8266_count()
            + (unsigned long long)(unsigned int)microseconds * ESP8266_TICKS_PER_MICROSECOND);
    }
}

void ChipSharp_Runtime_DelayMilliseconds(chipsharp_i32 milliseconds)
{
    if (milliseconds > 0)
    {
        sleep_until(chipsharp_esp8266_count()
            + (unsigned long long)(unsigned int)milliseconds * 1000u * ESP8266_TICKS_PER_MICROSECOND);
    }
}

// ---- The clock and the uptime ------------------------------------------------------------------------------------

// Microseconds since the program started: the count, which chipsharp_chip_init started at 0.
static unsigned long long uptime_microseconds(void)
{
    return chipsharp_esp8266_count() / ESP8266_TICKS_PER_MICROSECOND;
}

// The software clock, in DateTime's ticks of 100 ns: the date it was given (Clock.Start), or 1 January 2000 until it is
// given one, and the uptime then. Read and written with interrupts masked, so that a handler that starts the clock never
// leaves half of it for Main to read.
static long long clock_ticks = 630822816000000000LL;
static unsigned long long clock_microseconds;

// DateTime.UtcNow, DateTime.Now: the chip has no time zones, so both are the clock's date and the time since.
chipsharp_i64 ChipSharp_Runtime_ClockUtcTicks(void)
{
    unsigned int ps = esp8266_interrupts_off();
    long long ticks = clock_ticks;
    unsigned long long since = uptime_microseconds() - clock_microseconds;
    esp8266_interrupts_back(ps);
    return ticks + (long long)since * 10;
}

chipsharp_i64 ChipSharp_Runtime_ClockLocalTicks(void)
{
    return ChipSharp_Runtime_ClockUtcTicks();
}

// Clock.Start(date): the clock counts from date's ticks from now on.
void ChipSharp_Runtime_ClockStart(chipsharp_i64 ticks)
{
    unsigned int ps = esp8266_interrupts_off();
    clock_ticks = ticks;
    clock_microseconds = uptime_microseconds();
    esp8266_interrupts_back(ps);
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

// Interrupts.Off: PS as it was, with the level-1 interrupts masked (PS.INTLEVEL 1); Restore puts PS back. The delays
// poll the count meanwhile (above), and the count's rounds are found as long as it is looked at once a round (82.6 s).
chipsharp_i32 ChipSharp_Runtime_InterruptsOff(void)
{
    return (chipsharp_i32)esp8266_interrupts_off();
}

void ChipSharp_Runtime_InterruptsRestore(chipsharp_i32 state)
{
    esp8266_interrupts_back((unsigned int)state);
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
