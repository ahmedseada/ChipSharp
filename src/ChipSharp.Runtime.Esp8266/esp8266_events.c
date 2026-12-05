// ChipSharp runtime for the Espressif ESP8266: the events a program's [Interrupt] methods handle.
//
// Freestanding, like esp8266_runtime.c. The compiler gives each handler an entry that takes the place of the level-1
// dispatch's weak chipsharp_isr_irq<n>, where n comes from the target's "interrupts" table (esp8266.json): "timer" is 10
// and "pin" 11, edge lines of the core that nothing on the chip raises and the runtime never enables, so the dispatch never
// runs them by itself: the runtime's own handlers call them once they found the event. The entry calls this file's clear
// function for the event first, then the handler.
//
//   ChipSharp_Runtime_Timer...         ChipSharp.Hardware.Timing.Every..., After... and Stop: the timer event, at the times of
//                                      the 64-bit count (esp8266_runtime.c), whose CCOMPARE0 interrupt (CPU interrupt 6)
//                                      comes at the soonest of them, the delays' end and the count's own look; its handler
//                                      calls chipsharp_esp8266_timer_due, which runs the entry, chipsharp_isr_irq10
//   chipsharp_clear_timer_event        for Every, the next time; for After, none
//   ChipSharp_Runtime_Pin...           ChipSharp.Hardware.Pin.Watch, WatchRising, WatchFalling and Unwatch: the pin event,
//                                      on the GPIO's interrupt (CPU interrupt 4, ETS_GPIO_INUM in rom/ets_sys.h), whose
//                                      handler here calls the program's entry, chipsharp_isr_irq11
//   chipsharp_clear_pin_event          nothing to clear: the handler of interrupt 4 has done it
//
// Every interrupt has level 1, and a handler runs with PS.INTLEVEL 1, so one never interrupts another: each runs to its
// end first.
//
// The pins' changes come as the GPIO's edge interrupts: GPIO_PINn's INT_TYPE 1 (rising), 2 (falling) or 3 (both) (the
// RTOS SDK's gpio_int_type_t, gpio_struct.h), each pin's change setting its bit of GPIO_STATUS, which GPIO_STATUS_W1TC
// clears; the GPIO's interrupt is high while a bit of GPIO_STATUS is (the RTOS SDK's gpio_intr_service reads STATUS and
// clears what it read). GPIO16, the RTC's pad, has no interrupt (the RTOS SDK's gpio_set_intr_type refuses it): watching it
// stops the program with a message.

#include "chipsharp_hardware.h"
#include "esp8266_chip.h"

// The longest time of the timer event, so that two times compare by the sign of their difference: 2147483 ms, about 35
// minutes (and 2^31 - 1 microseconds), as on the other chips.
#define MAX_MILLISECONDS 2147483u

// GPIO_PINn's INT_TYPE: rising, falling, both
#define RISING 1u
#define FALLING 2u
#define BOTH 3u

// ---- The timer event ---------------------------------------------------------------------------------------------

// The count of the event's next time (0: the timer is stopped), and the cycles from one time to the next (0 for once)
unsigned long long chipsharp_esp8266_timer_next;
static unsigned long long timer_period;

// The timer event's entry: the program's [Interrupt(Event.Timer)] method (the code generator's), or the dispatch's weak
// chipsharp_unhandled_interrupt when the program has none
void chipsharp_isr_irq10(void);

void chipsharp_esp8266_timer_due(void)
{
    chipsharp_isr_irq10();
}

// The entry calls this before the handler. A time missed while a handler ran too long comes at once (CCOMPARE0 is set a
// margin from now for a time already past: chipsharp_esp8266_arm), so that Every runs the handler as many times as the
// time says.
void chipsharp_clear_timer_event(void)
{
    chipsharp_esp8266_timer_next = timer_period != 0 ? chipsharp_esp8266_timer_next + timer_period : 0;
}

// The event comes first after ticks cycles, then every period cycles (0: only once); 0 ticks and period: stopped.
static void start_timer(unsigned long long ticks, unsigned long long period, int stop)
{
    unsigned int ps = esp8266_interrupts_off();
    timer_period = period;
    chipsharp_esp8266_timer_next = stop ? 0 : chipsharp_esp8266_count() + ticks;
    chipsharp_esp8266_arm();
    esp8266_interrupts_back(ps);
}

static unsigned long long milliseconds_as_ticks(chipsharp_i32 milliseconds)
{
    if (milliseconds <= 0)
    {
        return 0;
    }

    unsigned int capped = (unsigned int)milliseconds > MAX_MILLISECONDS ? MAX_MILLISECONDS : (unsigned int)milliseconds;
    return (unsigned long long)capped * 1000u * ESP8266_TICKS_PER_MICROSECOND;
}

static unsigned long long microseconds_as_ticks(chipsharp_i32 microseconds)
{
    return microseconds > 0 ? (unsigned long long)(unsigned int)microseconds * ESP8266_TICKS_PER_MICROSECOND : 0;
}

static void every(unsigned long long ticks)
{
    start_timer(ticks, ticks, ticks == 0);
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
    start_timer(milliseconds_as_ticks(milliseconds), 0, 0);
}

void ChipSharp_Runtime_TimerAfterMicroseconds(chipsharp_i32 microseconds)
{
    start_timer(microseconds_as_ticks(microseconds), 0, 0);
}

void ChipSharp_Runtime_TimerStop(void)
{
    start_timer(0, 0, 1);
}

// ---- The pin event -----------------------------------------------------------------------------------------------

// The pins watched, a bit each (GPIO0-15), for chipsharp_before_halt: not 0 while any is
unsigned int chipsharp_esp8266_pins_watched;
static unsigned int pins_started; // the GPIO's CPU interrupt is enabled

// The pin event's entry: the program's [Interrupt(Event.Pin)] method, or the dispatch's weak chipsharp_unhandled_interrupt
void chipsharp_isr_irq11(void);

// From now on the pin's changes, as asked (INT_TYPE: 0 none), run the handler; changes from before are forgotten. The pin's
// input is on first (as for Pin.Read: the pad is the GPIO's, its driver as it was).
static void watch(chipsharp_i32 pin, unsigned int type)
{
    if (pin == ESP8266_RTC_PIN)
    {
        chipsharp_hardware_failure("System.ArgumentException: GPIO {0} cannot be watched: it is the RTC's pin (D0 on the "
            "D1 Mini), which has no interrupt on the ESP8266; watch one of GPIO 0-15. (Parameter 'pin')", pin, 0, 0, 0);
    }

    if (chipsharp_esp8266_iomux(pin) == 0)
    {
        return;
    }

    unsigned int bit = 1u << pin;
    unsigned int ps = esp8266_interrupts_off();
    if (type != 0)
    {
        chipsharp_esp8266_select_gpio(pin);
    }

    ESP8266_GPIO_PIN(pin) = (ESP8266_GPIO_PIN(pin) & ~ESP8266_GPIO_PIN_INT_TYPE_MASK) | (type << ESP8266_GPIO_PIN_INT_TYPE_SHIFT);
    ESP8266_GPIO_STATUS_W1TC = bit;
    chipsharp_esp8266_pins_watched = type != 0 ? chipsharp_esp8266_pins_watched | bit : chipsharp_esp8266_pins_watched & ~bit;
    if (type != 0 && !pins_started)
    {
        esp8266_cpu_interrupt(ESP8266_CPU_GPIO, 1);
        pins_started = 1;
    }

    esp8266_interrupts_back(ps);
}

// The GPIO's interrupt (CPU interrupt 4): the changes that came (GPIO_STATUS) cleared, then, for one of a watched pin, the
// program's handler runs (its entry), once for the changes of every pin that came together.
void chipsharp_isr_irq4(void)
{
    unsigned int changed = ESP8266_GPIO_STATUS & 0xffffu;
    ESP8266_GPIO_STATUS_W1TC = changed;
    if ((changed & chipsharp_esp8266_pins_watched) != 0)
    {
        chipsharp_isr_irq11();
    }
}

// The entry calls this before the handler: the changes are cleared already (above). A change that comes after them runs
// the handler again.
void chipsharp_clear_pin_event(void)
{
}

void ChipSharp_Runtime_PinWatch(chipsharp_i32 pin)
{
    watch(pin, BOTH);
}

void ChipSharp_Runtime_PinWatchRising(chipsharp_i32 pin)
{
    watch(pin, RISING);
}

void ChipSharp_Runtime_PinWatchFalling(chipsharp_i32 pin)
{
    watch(pin, FALLING);
}

void ChipSharp_Runtime_PinUnwatch(chipsharp_i32 pin)
{
    if (pin != ESP8266_RTC_PIN)
    {
        watch(pin, 0);
    }
}
