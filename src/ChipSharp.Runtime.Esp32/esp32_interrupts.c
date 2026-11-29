// ChipSharp runtime for the Espressif ESP32: the events a program's [Interrupt] methods handle.
//
// Freestanding, like esp32_runtime.c. The compiler gives each handler an entry that takes the place of the level-1
// dispatch's weak chipsharp_isr_irq<n>, where n comes from the target's "interrupts" table (esp32.json): "timer" is CPU
// interrupt 3 and "pin" 7 (esp32_chip.h has the whole routing). The entry calls this file's clear function for the event
// first, then the handler. The timer's entry runs as its CPU interrupt's handler; the pin event's, as the ATmega328P's
// events do, is called by the runtime's own handler of the GPIO's interrupt once it has found a change the program
// watches (7 is the number of the core's software interrupt, which nothing raises: its entry is the pin event's).
//
//   ChipSharp_Runtime_Timer...         ChipSharp.Hardware.Timing.Every..., After... and Stop: the timer event, on TIMG0's
//                                      timer 1 and its alarm (the source TG0_T1_LEVEL, routed to CPU interrupt 3); the
//                                      delays use timer 0
//   chipsharp_clear_timer_event        clears the alarm's interrupt and, for Every, arms the next time
//   ChipSharp_Runtime_Pin...           ChipSharp.Hardware.Pin.Watch, WatchRising, WatchFalling and Unwatch: the pin event,
//                                      on the GPIO's interrupts (the source GPIO, routed to CPU interrupt 9, whose handler
//                                      here, pins_changed, calls the program's entry, chipsharp_isr_irq7)
//   chipsharp_clear_pin_event          nothing to clear: the handler of interrupt 9 has done it
//
// Every interrupt has level 1, and a handler runs with PS.INTLEVEL 1, so one never interrupts another: each runs to its
// end first.
//
// The pins' changes come as level interrupts, not edge ones. On the ESP32 an edge interrupt can be lost when the status
// registers of its group (GPIO 0-31, GPIO 32-39) are written, as clearing another pin's status does (ESP32 errata
// GPIO-3.14, every revision, "No fix scheduled": "Within the Same Group of GPIO Pins, Edge Interrupts Cannot Be Used
// Together With Other Interrupts"), so a program that watches two pins could miss a press. The errata's workaround is the
// runtime's: a watched pin's interrupt is the level it is not at (GPIO_PINn's INT_TYPE 5, high, while it is low; 4, low,
// while it is high), and when it comes the pin has changed: the handler turns the type to the other level (the next
// change), clears the status after it (a level that still holds sets it again), and the change is a rising one when the
// type was high, a falling one when it was low, whatever the pin reads by then. A change the program watches (Watch both,
// WatchRising the rising ones, WatchFalling the falling ones) runs the program's handler, once for the changes of every
// pin that came together; one it does not watch only waits for the next.

#include "chipsharp_hardware.h"
#include "esp32_chip.h"

// The longest time of the timer event, so that two times compare by the sign of their difference: 2147483 ms, about 35
// minutes (and 2^31 - 1 microseconds), as on the other chips.
#define MAX_MILLISECONDS 2147483u

// GPIO_PINn's INT_TYPE (TRM v5, GPIO_PINn_REG: 4 low level, 5 high level) and INT_ENA's bit of the PRO CPU's interrupt
// (ESP-IDF's gpio_ll.h, GPIO_LL_PRO_CPU_INTR_ENA: BIT(2) of the field)
#define LOW_LEVEL 4u
#define HIGH_LEVEL 5u
#define PRO_CPU_INTERRUPT 4u

// ---- The timer event ---------------------------------------------------------------------------------------------

static unsigned long long timer_next;   // the count timer 1's alarm is armed for
static unsigned long long timer_period; // ticks from one time to the next; 0 for once (After)
static unsigned int timer_started;      // timer 1 counts, and its alarm's interrupt is routed and enabled

// The alarm's interrupt off, and what it raised cleared. Interrupts are masked.
static void stop_timer(void)
{
    TIMG0_INT_ENA_TIMERS &= ~TIMG0_INT_ENA_TIMERS_T1_INT_ENA_MASK;
    ESP32_TIMER(1, ESP32_TIMER_CONFIG) &= ~TIMG0_T1CONFIG_ALARM_EN_MASK;
    TIMG0_INT_CLR_TIMERS = TIMG0_INT_CLR_TIMERS_T1_INT_CLR_MASK;
}

// The event comes first after ticks, then every period ticks (0: only once). Timer 1 is set up as timer 0 (esp32_runtime.c's
// start_clock) the first time: it counts the same ticks, from 0 then.
static void start_timer(unsigned long long ticks, unsigned long long period)
{
    unsigned int ps = esp32_interrupts_off();
    stop_timer();
    if (!timer_started)
    {
        ESP32_TIMER(1, ESP32_TIMER_CONFIG) = TIMG0_T1CONFIG_INCREASE_MASK | TIMG0_T1CONFIG_DIVIDER(ESP32_TIMER_DIVIDER);
        ESP32_TIMER(1, ESP32_TIMER_LOAD_LO) = 0;
        ESP32_TIMER(1, ESP32_TIMER_LOAD_HI) = 0;
        ESP32_TIMER(1, ESP32_TIMER_LOAD) = 1;
        ESP32_TIMER(1, ESP32_TIMER_CONFIG) |= TIMG0_T1CONFIG_EN_MASK | TIMG0_T1CONFIG_LEVEL_INT_EN_MASK;
        esp32_route(ESP32_IRQ_TG0_T1_LEVEL, ESP32_CPU_TIMER_EVENT);
        esp32_cpu_interrupt(ESP32_CPU_TIMER_EVENT, 1);
        timer_started = 1;
    }

    timer_period = period;
    timer_next = chipsharp_esp32_count(1) + ticks;
    chipsharp_esp32_alarm(1, timer_next);
    TIMG0_INT_ENA_TIMERS |= TIMG0_INT_ENA_TIMERS_T1_INT_ENA_MASK;
    esp32_interrupts_back(ps);
}

// The interrupt entry calls this before the handler. A time missed while a handler ran too long comes at once (the alarm
// for a time already past comes 2 microseconds from now: chipsharp_esp32_alarm), so that Every runs the handler as many
// times as the time says.
void chipsharp_clear_timer_event(void)
{
    TIMG0_INT_CLR_TIMERS = TIMG0_INT_CLR_TIMERS_T1_INT_CLR_MASK;
    if (timer_period != 0)
    {
        timer_next += timer_period;
        chipsharp_esp32_alarm(1, timer_next);
    }
    else
    {
        TIMG0_INT_ENA_TIMERS &= ~TIMG0_INT_ENA_TIMERS_T1_INT_ENA_MASK;
    }
}

static unsigned long long milliseconds_as_ticks(chipsharp_i32 milliseconds)
{
    if (milliseconds <= 0)
    {
        return 0;
    }

    unsigned int capped = (unsigned int)milliseconds > MAX_MILLISECONDS ? MAX_MILLISECONDS : (unsigned int)milliseconds;
    return (unsigned long long)capped * 1000u * ESP32_TICKS_PER_MICROSECOND;
}

static unsigned long long microseconds_as_ticks(chipsharp_i32 microseconds)
{
    return microseconds > 0 ? (unsigned long long)(unsigned int)microseconds * ESP32_TICKS_PER_MICROSECOND : 0;
}

static void every(unsigned long long ticks)
{
    if (ticks == 0)
    {
        unsigned int ps = esp32_interrupts_off();
        stop_timer();
        esp32_interrupts_back(ps);
    }
    else
    {
        start_timer(ticks, ticks);
    }
}

void ChipSharp_Runtime_TimerEveryMilliseconds(chipsharp_i32 milliseconds)
{
    every(milliseconds_as_ticks(milliseconds));
}

void ChipSharp_Runtime_TimerEveryMicroseconds(chipsharp_i32 microseconds)
{
    every(microseconds_as_ticks(microseconds));
}

void ChipSharp_Runtime_TimerAfterMilliseconds(chipsharp_i32 milliseconds)
{
    start_timer(milliseconds_as_ticks(milliseconds), 0);
}

void ChipSharp_Runtime_TimerAfterMicroseconds(chipsharp_i32 microseconds)
{
    start_timer(microseconds_as_ticks(microseconds), 0);
}

void ChipSharp_Runtime_TimerStop(void)
{
    every(0);
}

// ---- The pin event -----------------------------------------------------------------------------------------------

// The pins whose rising and whose falling changes the program watches, by bank (GPIO 0-31, 32-39), a bit each.
static unsigned int watched_rising[2];
static unsigned int watched_falling[2];
static unsigned int pins_started; // the GPIO source is routed, and its CPU interrupt enabled

// The pin event's entry: the program's [Interrupt(Event.Pin)] method (the code generator's), or the dispatch's weak
// chipsharp_unhandled_interrupt when the program has none
void chipsharp_isr_irq7(void);

static void pins_changed(void);

// From now on the pin's rising and falling changes, as asked, run the handler; changes from before are forgotten. The pin's
// input is on first (as for Pin.Read), then its interrupt is the level it is not at now. Neither: the pin's interrupt off.
static void watch(chipsharp_i32 pin, unsigned int rising, unsigned int falling)
{
    const struct esp32_pad *pad = chipsharp_esp32_pad(pin);
    if (pad == 0)
    {
        return;
    }

    unsigned int bank = ESP32_BANK(pin);
    unsigned int bit = ESP32_BIT(pin);
    unsigned int ps = esp32_interrupts_off();
    uint32_t config = ESP32_GPIO_PIN(pin) & ~(GPIO_PIN0_INT_TYPE_MASK | GPIO_PIN0_INT_ENA_MASK);
    if (rising || falling)
    {
        chipsharp_esp32_pad_input(pad);
        unsigned int high = (ESP32_GPIO_IN(bank) & bit) != 0;
        config |= GPIO_PIN0_INT_TYPE(high ? LOW_LEVEL : HIGH_LEVEL) | GPIO_PIN0_INT_ENA(PRO_CPU_INTERRUPT);
    }

    ESP32_GPIO_PIN(pin) = config;
    ESP32_GPIO_STATUS_CLEAR(bank) = bit;
    watched_rising[bank] = rising ? watched_rising[bank] | bit : watched_rising[bank] & ~bit;
    watched_falling[bank] = falling ? watched_falling[bank] | bit : watched_falling[bank] & ~bit;
    if ((rising || falling) && !pins_started)
    {
        chipsharp_esp32_gpio_handler = pins_changed;
        esp32_route(ESP32_IRQ_GPIO, ESP32_CPU_GPIO);
        esp32_cpu_interrupt(ESP32_CPU_GPIO, 1);
        pins_started = 1;
    }

    esp32_interrupts_back(ps);
}

// The GPIO's interrupt (CPU interrupt 9, whose chipsharp_isr_irq9 in esp32_runtime.c calls this): each pin whose level
// interrupt came (GPIO_PCPU_INT, GPIO_PCPU_INT1) has changed; its type goes to
// the other level, then its status is cleared; then, for a change the program watches, the program's handler runs (its
// entry), here, in the same interrupt: an interrupt more to enter would add as long again (some 200 cycles of the
// level-1 entry's saving and spilling at the crystal's 40 MHz).
static void pins_changed(void)
{
    unsigned int changed = 0;
    for (unsigned int bank = 0; bank < 2; bank++)
    {
        unsigned int pending = ESP32_GPIO_PRO_INTERRUPTS(bank);
        while (pending != 0)
        {
            unsigned int bit = pending & (0u - pending);
            pending &= pending - 1u;
            unsigned int pin = 32u * bank + (unsigned int)__builtin_ctz(bit);
            uint32_t config = ESP32_GPIO_PIN(pin);
            unsigned int rose = (config & GPIO_PIN0_INT_TYPE_MASK) == GPIO_PIN0_INT_TYPE(HIGH_LEVEL);
            ESP32_GPIO_PIN(pin) = (config & ~GPIO_PIN0_INT_TYPE_MASK) | GPIO_PIN0_INT_TYPE(rose ? LOW_LEVEL : HIGH_LEVEL);
            ESP32_GPIO_STATUS_CLEAR(bank) = bit;
            changed |= (rose ? watched_rising[bank] : watched_falling[bank]) & bit;
        }
    }

    if (changed != 0)
    {
        chipsharp_isr_irq7();
    }
}

// The entry calls this before the handler: the changes are cleared already (above). A change that comes after them runs
// the handler again.
void chipsharp_clear_pin_event(void)
{
}

void ChipSharp_Runtime_PinWatch(chipsharp_i32 pin)
{
    watch(pin, 1, 1);
}

void ChipSharp_Runtime_PinWatchRising(chipsharp_i32 pin)
{
    watch(pin, 1, 0);
}

void ChipSharp_Runtime_PinWatchFalling(chipsharp_i32 pin)
{
    watch(pin, 0, 1);
}

void ChipSharp_Runtime_PinUnwatch(chipsharp_i32 pin)
{
    watch(pin, 0, 0);
}
