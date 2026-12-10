// ChipSharp runtime for the Espressif ESP32: pulse counters, ChipSharp.Hardware.PulseCounter, on the PCNT.
//
// Freestanding, like esp32_runtime.c. The ESP32's pulse counter (PCNT, 0x3ff57000; TRM v5, chapter 23) has eight units,
// each a 16-bit signed counter with two channels; a channel counts the edges of its signal input, which the GPIO matrix
// connects to any pin (gpio_sig_map.h: unit u's channel 0 is PCNT_SIG_CH0_IN<u>, signal 39 + 4u for units 0-4, 71 +
// 4(u - 5) for units 5-7). So any pin is an input of it ("pinFunctions"."pulseCounter": GPIO 0-19, 21-23, 25-27, 32-39),
// and up to 8 pins count at once ("pulseCounter": 8).
//
//   ChipSharp_Runtime_PulseCounterOpen     PulseCounter.Open: a unit counts the pin's rising edges from 0
//   ChipSharp_Runtime_PulseCounterRead     PulseCounter.Read: the count, 32 bits (below)
//   ChipSharp_Runtime_PulseCounterClear    PulseCounter.Clear: the count back to 0
//   ChipSharp_Runtime_PulseCounterMeasure  PulseCounter.Measure: the edges in a window CCOUNT times
//   ChipSharp_Runtime_PulseCounterGate     PulseCounter.Gate: an output high for an exact number of the signal's periods
//   ChipSharp_Runtime_PulseCounterClose    PulseCounter.Close: the unit free again
//
// A unit as Open sets it (CONF0): channel 0 adds 1 at each rising edge of the pin (POS_MODE 1) and nothing at a falling
// one (NEG_MODE 0), whatever its control input says (LCTRL_MODE and HCTRL_MODE 0: "no modification"; the control input
// is not connected); channel 1 does nothing. The input filter is off (FILTER_EN 0): at its reset value it drops every
// pulse shorter than 16 APB cycles, 400 ns here, which a 1.25 MHz signal's halves already are. Without it the PCNT
// samples the pin at the APB's 40 MHz (TRM 23.2.2: "the signal inputs are sampled on APB_CLK edges"), so a high or low
// shorter than 25 ns can be missed: the TRM's 40 MHz is at an APB of 80 MHz; here, on the crystal, the most is 20 MHz
// in theory, and about 10 MHz with each half at least two APB cycles long, the rate this file is written for.
//
// 32 bits from 16. The counter wraps at its high limit: with THR_H_LIM_EN and CNT_H_LIM 32767 it goes 0 to 32766, and
// the 32767th edge puts it back to 0 and sets the unit's bit of INT_RAW (TRM 23.2.3: "this will reset the counter to
// 0"). Each function of this file adds 32767 to the unit's base when it finds that bit set, and clears it, so the count
// is base + counter. The bit remembers one wrap, not two: the count is right while the program calls PulseCounter for
// the pin at least once every 32767 edges (at 1 MHz, every 32 ms). Measure and Gate look often enough themselves. No
// interrupt does it: the dispatch names every CPU interrupt's handler in every program (xtensa_dispatch.c), so a
// handler of the PCNT's would be in every program that never counts.
//
// Measure's window is the CPU's cycle counter's (CCOUNT: the CPU's 40 MHz, the crystal, 25 ns a cycle): both ends are
// a read of the counter right after CCOUNT reaches them, with interrupts masked, so it is exact to a few cycles. Between
// them it sleeps (Timing's delays, TIMG0's timer 0), waking every millisecond to look at the wrap.
//
// Gate counts too: it takes a unit no pin counts, for the time it runs, which counts the pin's falling edges (NEG_MODE
// 1), and polls that count with interrupts masked: it sets the output (GPIO_OUT_W1TS) at the first falling edge it sees
// (one counted before its first look, while it was set up, is not its) and clears it (W1TC) once periods more are
// counted. The count never misses an edge, whatever the loop's speed (a loop that read the pin's level sees its high half
// each time when it takes about as long as a period). What polling costs is the time from a falling edge to the output's
// change: a look at the count register is an L32I, an EXTUI and a branch (no MEMW), four in a row, 64 between two looks
// at CCOUNT, and the store follows the look that sees the edge; in chipsim (a peripheral access 4 cycles, a taken branch
// 3) the output changes 190 to 440 ns after the edge. A part that samples the output a few of its cycles after its
// rising edge (a Padauk chip's calibration loop: 2 cycles after, 5 after the falling edge) keeps step while that time is
// shorter than its window: at a 2 MHz part (a 286 kHz signal, 2.5 us) by far, at 8 MHz (1.14 MHz, 625 ns) still. So
// Gate needs a unit free while it runs: 7 pins at most may count then.
//
// A pin the chip does not have, a ninth pin, a use before Open, and a time or count at or below 0 stop the program with
// a message (chipsharp_hardware_failure, esp32_failures.c).
//
// Compiled in esp32_pwm.c's object, not one of its own: the ESP image carries the SHA-256 of the whole ELF file
// (esp_app_desc_t's app_elf_sha256), and an object more puts its file's name in the ELF file's symbol table even when
// the linker keeps none of its code. So a program that never counts has the image it had before.

#ifndef ESP32_PULSE_COUNTER_H
#define ESP32_PULSE_COUNTER_H

#include "chipsharp_hardware.h"
#include "esp32_chip.h"
#include "esp32_bus.h"

#define COUNTER_UNITS 8
#define COUNTER_LIMIT 32767u                  // CNT_H_LIM: the edges between two wraps
#define COUNTER_CYCLES_PER_MICROSECOND 40u    // CCOUNT at the CPU's 40 MHz
#define COUNTER_WAKE_MICROSECONDS 1000u       // Measure looks at the wrap at least this often: 20000 edges at 20 MHz
#define COUNTER_SPIN_MICROSECONDS 50u         // and spins, interrupts masked, for the last of its window

// Unit u's registers: CONF0, CONF1, CONF2 0x0c apart (TRM 23.3), its count 4 apart
#define COUNTER_CONF0(u) (*(volatile uint32_t *)(PCNT_U0_CONF0_ADDRESS + 0x0cu * (unsigned int)(u)))
#define COUNTER_CONF1(u) (*(volatile uint32_t *)(PCNT_U0_CONF1_ADDRESS + 0x0cu * (unsigned int)(u)))
#define COUNTER_CONF2(u) (*(volatile uint32_t *)(PCNT_U0_CONF2_ADDRESS + 0x0cu * (unsigned int)(u)))
#define COUNTER_COUNT(u) (*(volatile uint32_t *)(PCNT_U0_CNT_ADDRESS + 4u * (unsigned int)(u)))

// CTRL: unit u's PLUS_CNT_RST (bit 2u: the counter held at 0) and CNT_PAUSE (bit 2u + 1); CLK_EN (16) forces the
// registers' clock on (reset 0: "only when the application writes registers")
#define COUNTER_CTRL_RESET(u) (1u << (2u * (unsigned int)(u)))
#define COUNTER_CTRL_PAUSE(u) (1u << (2u * (unsigned int)(u) + 1u))

// The GPIO matrix's constant low input (ESP-IDF's GPIO_MATRIX_CONST_ZERO_INPUT on the ESP32), for a unit let go
#define COUNTER_INPUT_LOW 0x30u

static unsigned int counter_started;           // the PCNT's clock is on and every unit free
static signed char counter_pin[COUNTER_UNITS];  // the pin a unit counts, or -1
static uint32_t counter_base[COUNTER_UNITS];    // the edges of the wraps seen

// Unit u's channel 0 signal in the GPIO matrix
static unsigned int counter_signal(unsigned int unit)
{
    return unit < 5u ? 39u + 4u * unit : 71u + 4u * (unit - 5u);
}

static inline unsigned int counter_cycles(void)
{
    unsigned int count;
    __asm__ volatile("rsr %0, CCOUNT" : "=r"(count));
    return count;
}

// Gate's look at a unit's count register, and its write of the output: an L32I and an EXTUI of the low 16 bits, an
// S32I, with no MEMW before them (which clang puts before every volatile access): the loop reads one register again and
// again, and the store's order against it is the program's order anyway. Each look is a few cycles shorter so.
static inline unsigned int counter_peek(volatile uint32_t *counter)
{
    unsigned int value;
    __asm__ volatile("l32i %0, %1, 0\n\textui %0, %0, 0, 16" : "=r"(value) : "r"(counter));
    return value;
}

static inline void counter_poke(volatile uint32_t *port, unsigned int bit)
{
    __asm__ volatile("s32i %0, %1, 0" : : "r"(bit), "r"(port) : "memory");
}

static void counter_check_pin(chipsharp_i32 pin)
{
    if (chipsharp_esp32_pad(pin) == 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: GPIO {0} cannot be a pulse counter's input: the "
            "ESP32's are GPIO 0-19, 21-23, 25-27 and 32-39. (Parameter 'pin')", pin, 0, 0, 0);
    }
}

// The unit that counts pin; -1 for none.
static int counter_find(chipsharp_i32 pin)
{
    for (int unit = 0; counter_started && unit < COUNTER_UNITS; unit++)
    {
        if (counter_pin[unit] == pin)
        {
            return unit;
        }
    }

    return -1;
}

// The unit that counts pin, which must be open.
static unsigned int counter_unit(chipsharp_i32 pin)
{
    counter_check_pin(pin);
    int unit = counter_find(pin);
    if (unit < 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} does not count: call "
            "PulseCounter.Open({0}) first.", pin, 0, 0, 0);
    }

    return (unsigned int)unit;
}

// The count of unit u, with interrupts masked: a wrap whose INT_RAW bit is set is added to the base first (the counter
// read again after the bit is seen, so a wrap between the two reads is never half counted).
static uint32_t counter_count(unsigned int unit)
{
    unsigned int ps = esp32_interrupts_off();
    uint32_t count = COUNTER_COUNT(unit) & 0xffffu;
    if ((PCNT_INT_RAW & (1u << unit)) != 0)
    {
        PCNT_INT_CLR = 1u << unit;
        count = COUNTER_COUNT(unit) & 0xffffu;
        counter_base[unit] += COUNTER_LIMIT;
    }

    uint32_t total = counter_base[unit] + count;
    esp32_interrupts_back(ps);
    return total;
}

// Unit u's counter to 0, its wrap forgotten: PLUS_CNT_RST set and cleared (ESP-IDF's pcnt_ll_clear_count).
static void counter_restart(unsigned int unit)
{
    unsigned int ps = esp32_interrupts_off();
    PCNT_CTRL |= COUNTER_CTRL_RESET(unit);
    PCNT_INT_CLR = 1u << unit;
    counter_base[unit] = 0;
    PCNT_CTRL &= ~COUNTER_CTRL_RESET(unit);
    esp32_interrupts_back(ps);
}

// The PCNT's clock on and its registers reset (DPORT's PCNT bits, ESP-IDF's pcnt_ll_enable_bus_clock and
// pcnt_ll_reset_register): every unit held at 0 (CTRL's reset value), no interrupt enabled.
static void counter_start(void)
{
    for (int unit = 0; unit < COUNTER_UNITS; unit++)
    {
        counter_pin[unit] = -1;
    }

    esp32_peripheral_reset(DPORT_PERIP_CLK_EN_PCNT_CLK_EN_MASK);
    PCNT_INT_ENA = 0;
    PCNT_CTRL |= PCNT_CTRL_CLK_EN_MASK;
    counter_started = 1;
}

void ChipSharp_Runtime_PulseCounterOpen(chipsharp_i32 pin)
{
    counter_check_pin(pin);
    if (!counter_started)
    {
        counter_start();
    }

    int unit = counter_find(pin);
    for (int free = 0; unit < 0 && free < COUNTER_UNITS; free++)
    {
        if (counter_pin[free] < 0)
        {
            unit = free;
        }
    }

    if (unit < 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} cannot count: the ESP32's PCNT counts 8 "
            "pins at once, and 8 others count already (PulseCounter.Close one first).", pin, 0, 0, 0);
    }

    // the pin an input: not driven (GPIO_ENABLE's bit cleared, the simple output selected again, as Pin.Input does), its
    // pad the GPIO's with its input on, its pulls as they were (an RTC pad given to the IO_MUX)
    const struct esp32_pad *pad = chipsharp_esp32_pad(pin);
    ESP32_GPIO_ENABLE_CLEAR(ESP32_BANK(pin)) = ESP32_BIT(pin);
    if (pin < ESP32_FIRST_INPUT_ONLY)
    {
        ESP32_GPIO_OUT_SEL(pin) = ESP32_SIMPLE_GPIO_OUTPUT;
    }

    if (pad->rtc != 0)
    {
        ESP32_RTCIO(pad->rtc) &= ~(1u << pad->mux);
    }

    ESP32_IO_MUX(pad->iomux) = (ESP32_IO_MUX(pad->iomux) & ~IO_MUX_GPIO0_MCU_SEL_MASK)
        | IO_MUX_GPIO0_MCU_SEL(ESP32_IO_MUX_GPIO) | IO_MUX_GPIO0_FUN_IE_MASK;

    // the unit held at 0 while it is set up, then let go: it counts from 0
    unsigned int ps = esp32_interrupts_off();
    PCNT_CTRL |= COUNTER_CTRL_RESET(unit) | COUNTER_CTRL_PAUSE(unit);
    COUNTER_CONF0(unit) = PCNT_U0_CONF0_CH0_POS_MODE(1) | PCNT_U0_CONF0_THR_H_LIM_EN_MASK;
    COUNTER_CONF1(unit) = 0;
    COUNTER_CONF2(unit) = PCNT_U0_CONF2_CNT_H_LIM(COUNTER_LIMIT);
    esp32_connect_input(pin, counter_signal((unsigned int)unit));
    counter_pin[unit] = (signed char)pin;
    counter_base[unit] = 0;
    PCNT_INT_CLR = 1u << unit;
    PCNT_CTRL &= ~(COUNTER_CTRL_RESET(unit) | COUNTER_CTRL_PAUSE(unit));
    esp32_interrupts_back(ps);
}

chipsharp_u32 ChipSharp_Runtime_PulseCounterRead(chipsharp_i32 pin)
{
    return counter_count(counter_unit(pin));
}

void ChipSharp_Runtime_PulseCounterClear(chipsharp_i32 pin)
{
    counter_restart(counter_unit(pin));
}

// One window of at most 2^31 cycles (53 s), from CCOUNT `from` on: the count at its end, read right after CCOUNT
// reaches it.
static uint32_t counter_window(unsigned int unit, unsigned int from, unsigned int length)
{
    unsigned int end = from + length;
    for (;;)
    {
        int left = (int)(end - counter_cycles());
        if (left <= (int)(COUNTER_SPIN_MICROSECONDS * COUNTER_CYCLES_PER_MICROSECOND))
        {
            break;
        }

        unsigned int sleep = (unsigned int)left / COUNTER_CYCLES_PER_MICROSECOND - COUNTER_SPIN_MICROSECONDS;
        ChipSharp_Runtime_DelayMicroseconds((chipsharp_i32)(sleep < COUNTER_WAKE_MICROSECONDS ? sleep : COUNTER_WAKE_MICROSECONDS));
        (void)counter_count(unit);
    }

    unsigned int ps = esp32_interrupts_off();
    while ((int)(counter_cycles() - end) < 0)
    {
    }

    uint32_t count = counter_count(unit);
    esp32_interrupts_back(ps);
    return count;
}

chipsharp_i32 ChipSharp_Runtime_PulseCounterMeasure(chipsharp_i32 pin, chipsharp_i32 microseconds)
{
    unsigned int unit = counter_unit(pin);
    if (microseconds <= 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: PulseCounter.Measure's time is {0} us: it must be "
            "above 0. (Parameter 'microseconds')", microseconds, 0, 0, 0);
    }

    // the start: CCOUNT and the count read together, interrupts masked; then windows of 50 s at most, each starting
    // where the one before ended
    unsigned int ps = esp32_interrupts_off();
    unsigned int from = counter_cycles();
    uint32_t first = counter_count(unit);
    esp32_interrupts_back(ps);
    uint32_t last = first;
    unsigned int left = (unsigned int)microseconds;
    while (left > 0)
    {
        unsigned int part = left < 50000000u ? left : 50000000u;
        last = counter_window(unit, from, part * COUNTER_CYCLES_PER_MICROSECOND);
        from += part * COUNTER_CYCLES_PER_MICROSECOND;
        left -= part;
    }

    return (chipsharp_i32)(last - first);
}

// Gate's waits, with interrupts masked: until the falling edges the gate's unit counted reach a target (the first: the
// next it sees), then the output written at once (*port = bit: GPIO_OUT_W1TS or W1TC). The counter goes 0 to 32766 and wraps to 0 (its high limit), so
// a target within reach of the register's value before the next wrap is a value of the register itself: the loop
// compares the register with it, and the store follows the comparison (one read, a comparison and CCOUNT's a loop, a
// dozen cycles). A target beyond the next wrap is waited for wrap by wrap first. The time since the last edge is looked
// at in steps of at most 2^30 cycles (27 s), added up, so a timeout of any length costs a subtraction and a comparison a
// loop. 0, the output not written, once there has been no edge for gate->limit cycles.
struct counter_gate
{
    volatile uint32_t *counter;      // the unit's count register
    unsigned int raw;                // its value when last read
    uint32_t count;                  // the falling edges then
    unsigned int edge;               // CCOUNT at the last edge (or the last step of the time without one)
    unsigned int step;               // the time without an edge looked at in steps of this many cycles
    unsigned long long waited;       // the steps since the last edge
    unsigned long long limit;        // the timeout, in cycles
};

// The time without an edge, now that CCOUNT is now: 0 once it has passed the limit.
static int counter_gate_waiting(struct counter_gate *gate, unsigned int now)
{
    if (now - gate->edge > gate->step)
    {
        gate->waited += now - gate->edge;
        gate->edge = now;
        if (gate->waited > gate->limit)
        {
            return 0;
        }
    }

    return 1;
}

// The output written at the next falling edge the loop sees: the register read once right before the loop (an edge
// before that, while the gate was set up, is not the gate's), the store right after the read that differs. The count of
// that edge (the register's value before it, plus 1) in *first.
__attribute__((noinline)) static int counter_gate_first(struct counter_gate *gate, volatile uint32_t *port, unsigned int bit,
    uint32_t *first)
{
    volatile uint32_t *counter = gate->counter;
    unsigned int edge = gate->edge;
    unsigned int step = gate->step;
    unsigned int last = counter_peek(counter);
    unsigned int raw;
    for (;;)
    {
        // 64 looks at the register for each at the time, four in a row: a look is a read, a mask and a branch
        for (unsigned int round = 16; round != 0; round--)
        {
            if ((raw = counter_peek(counter)) != last || (raw = counter_peek(counter)) != last
                || (raw = counter_peek(counter)) != last || (raw = counter_peek(counter)) != last)
            {
                goto seen;
            }
        }

        unsigned int now = counter_cycles();
        if (now - edge > step)
        {
            gate->edge = edge;
            if (!counter_gate_waiting(gate, now))
            {
                return 0;
            }

            edge = gate->edge;
        }
    }

seen:
    counter_poke(port, bit);
    gate->raw = raw;
    gate->count = raw;
    gate->edge = counter_cycles();
    gate->waited = 0;
    *first = last + 1u;
    return 1;
}

// The output written once the falling edges reach target.
__attribute__((noinline)) static int counter_gate_at(struct counter_gate *gate, uint32_t target, volatile uint32_t *port,
    unsigned int bit)
{
    volatile uint32_t *counter = gate->counter;
    for (;;)
    {
        unsigned int last = gate->raw;
        uint32_t left = target - gate->count;
        if (left < COUNTER_LIMIT - last)
        {
            // within reach: the register's own value, the loop's state in registers, 64 looks at the register for
            // each at the time
            unsigned int goal = last + left;
            unsigned int edge = gate->edge;
            unsigned int step = gate->step;
            unsigned int raw;
            for (;;)
            {
                for (unsigned int round = 16; round != 0; round--)
                {
                    if ((raw = counter_peek(counter)) >= goal || (raw = counter_peek(counter)) >= goal
                        || (raw = counter_peek(counter)) >= goal || (raw = counter_peek(counter)) >= goal)
                    {
                        counter_poke(port, bit);
                        gate->raw = raw;
                        gate->count = target + (raw - goal);
                        gate->edge = counter_cycles();
                        gate->waited = 0;
                        return 1;
                    }
                }

                unsigned int now = counter_cycles();
                if (raw != last)
                {
                    last = raw;
                    edge = now;
                    gate->waited = 0;
                }
                else if (now - edge > step)
                {
                    gate->edge = edge;
                    if (!counter_gate_waiting(gate, now))
                    {
                        return 0;
                    }

                    edge = gate->edge;
                }
            }
        }

        // beyond the next wrap: the edges up to it
        for (;;)
        {
            unsigned int raw = counter_peek(counter);
            unsigned int now = counter_cycles();
            if (raw != last)
            {
                gate->count += raw > last ? raw - last : raw + COUNTER_LIMIT - last;
                gate->raw = raw;
                gate->edge = now;
                gate->waited = 0;
                if (raw < last)
                {
                    break;
                }

                last = raw;
            }
            else if (!counter_gate_waiting(gate, now))
            {
                return 0;
            }
        }
    }
}

chipsharp_i32 ChipSharp_Runtime_PulseCounterGate(chipsharp_i32 pin, chipsharp_i32 output, chipsharp_i32 periods,
    chipsharp_i32 timeout)
{
    (void)counter_unit(pin);
    if (!esp32_output_pin(output) || output == pin)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: GPIO {0} cannot be the gate's output: it must be a "
            "pin that can drive (GPIO 0-19, 21-23, 25-27, 32 and 33), not the counted pin. (Parameter 'output')", output,
            0, 0, 0);
    }

    if (periods <= 0 || timeout <= 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: PulseCounter.Gate's periods ({0}) and timeout "
            "({1} us) must be above 0.", periods, timeout, 0, 0);
    }

    // the gate's own unit, for the time it runs: one no pin counts
    int unit = counter_find(-1);
    if (unit < 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: PulseCounter.Gate needs a PCNT unit of its own while "
            "it runs, and 8 pins count already: the ESP32's PCNT has 8 units (PulseCounter.Close one first).", 0, 0, 0, 0);
    }

    ChipSharp_Runtime_PinWrite(output, 0);
    ChipSharp_Runtime_PinOutput(output);
    volatile uint32_t *set = &ESP32_GPIO_OUT_SET(ESP32_BANK(output));
    volatile uint32_t *clear = &ESP32_GPIO_OUT_CLEAR(ESP32_BANK(output));
    unsigned int bit = ESP32_BIT(output);

    // the unit counts the pin's falling edges (NEG_MODE 1), from 0
    unsigned int ps = esp32_interrupts_off();
    PCNT_CTRL |= COUNTER_CTRL_RESET(unit) | COUNTER_CTRL_PAUSE(unit);
    COUNTER_CONF0(unit) = PCNT_U0_CONF0_CH0_NEG_MODE(1) | PCNT_U0_CONF0_THR_H_LIM_EN_MASK;
    COUNTER_CONF1(unit) = 0;
    COUNTER_CONF2(unit) = PCNT_U0_CONF2_CNT_H_LIM(COUNTER_LIMIT);
    esp32_connect_input(pin, counter_signal((unsigned int)unit));
    PCNT_CTRL &= ~(COUNTER_CTRL_RESET(unit) | COUNTER_CTRL_PAUSE(unit));

    struct counter_gate gate;
    gate.counter = &COUNTER_COUNT(unit);
    gate.limit = (unsigned long long)(unsigned int)timeout * COUNTER_CYCLES_PER_MICROSECOND;
    gate.step = gate.limit < (1ull << 30) ? (unsigned int)gate.limit : 1u << 30;
    gate.waited = 0;

    // the output high at the next falling edge the gate sees, low at the periods-th after it (the register counts from
    // 0, and wraps only 32767 edges on)
    gate.edge = counter_cycles();
    uint32_t first = 0;
    int done = counter_gate_first(&gate, set, bit, &first)
        && counter_gate_at(&gate, first + (uint32_t)periods, clear, bit);
    *clear = bit;
    PCNT_CTRL |= COUNTER_CTRL_RESET(unit) | COUNTER_CTRL_PAUSE(unit);
    ESP32_IN_SEL(counter_signal((unsigned int)unit)) = COUNTER_INPUT_LOW | ESP32_IN_SEL_MATRIX;
    PCNT_INT_CLR = 1u << unit;
    esp32_interrupts_back(ps);
    return done;
}

void ChipSharp_Runtime_PulseCounterClose(chipsharp_i32 pin)
{
    int unit = counter_find(pin);
    if (unit < 0)
    {
        return;
    }

    unsigned int ps = esp32_interrupts_off();
    PCNT_CTRL |= COUNTER_CTRL_RESET(unit) | COUNTER_CTRL_PAUSE(unit);
    ESP32_IN_SEL(counter_signal((unsigned int)unit)) = COUNTER_INPUT_LOW | ESP32_IN_SEL_MATRIX;
    counter_pin[unit] = -1;
    esp32_interrupts_back(ps);
}

#endif
