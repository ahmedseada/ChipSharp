// ChipSharp runtime for Espressif's chips: pulse counters, ChipSharp.Hardware.PulseCounter, on the PCNT, shared by the
// ESP32-S3 and the ESP32-C6.
//
// Freestanding, like the layer's other files. The PCNT of the S3 (TRM v1.8, chapter 38) and of the C6 (TRM v1.2, chapter
// 31) is one design, register for register (their SVDs: the same names, CONF0-2 0x0c apart by unit, CNT from 0x30,
// INT_RAW 0x40, CTRL 0x60): 4 units, each a 16-bit counter with two channels, the ESP32's (esp32_pulse_counter.h) but for
// their number and CTRL's CLK_EN. A channel's signal input reads any pin through the GPIO matrix (unit u's channel 0:
// ESP_PCNT_SIGNAL0 + 4u, the S3's 33, the C6's 101: gpio_sig_map.h), so any GPIO counts ("pinFunctions"."pulseCounter"),
// 4 at once ("pulseCounter": 4). What differs is the chip's data, in its header: ESP_PCNT_UNITS, ESP_PCNT_SIGNAL0,
// ESP_PCNT_INPUT_LOW (the GPIO matrix's constant low input, 0x3c on both) and esp_pcnt_clock() (the S3's
// SYSTEM_PERIP_CLK_EN0 bit 10 and its reset, the C6's PCR_PCNT_CONF).
//
//   ChipSharp_Runtime_PulseCounterOpen     a unit counts the pin's rising edges from 0
//   ChipSharp_Runtime_PulseCounterRead     the count, 32 bits (below)
//   ChipSharp_Runtime_PulseCounterClear    the count back to 0
//   ChipSharp_Runtime_PulseCounterMeasure  the edges in a window SYSTIMER times
//   ChipSharp_Runtime_PulseCounterGate     an output high for an exact number of the signal's periods
//   ChipSharp_Runtime_PulseCounterClose    the unit free again
//
// A unit as the ESP32's: channel 0 adds 1 at each rising edge (POS_MODE 1), whatever its control input; the input
// filter off. The PCNT counts APB_CLK's edges (the S3's TRM: "There is only one clock in PCNT, which is APB_CLK"): the
// most is 40 MHz at an APB of 80 MHz (the S3's TRM), f_APB / 2 (the C6's); here the APB is the crystal's 40 MHz, so
// 20 MHz in theory, about 10 MHz with each half two APB cycles long.
//
// 32 bits from 16, as on the ESP32: the counter wraps at CNT_H_LIM 32767, setting the unit's bit of INT_RAW, which each
// call folds into the unit's base; one wrap is remembered, not two, so a program calls PulseCounter for the pin at least
// once every 32767 edges. No interrupt does it: its handler would be in every program.
//
// Measure's window is SYSTIMER's (unit 0, 16 ticks a microsecond: chipsharp_esp_ticks, a latched read): the count is read
// right after a read of SYSTIMER finds the window's end, interrupts masked, so the window is exact to a read of SYSTIMER
// (a fraction of a microsecond); between its ends it sleeps (Timing's delays), waking every millisecond for the wrap.
//
// Gate takes a unit no pin counts, for the time it runs, which counts the pin's falling edges (NEG_MODE 1), and polls it
// with interrupts masked: the output set (GPIO_OUT_W1TS) at the first falling edge it sees, cleared (W1TC) once periods
// more are counted, the store right after the look that sees the edge. The edge that ends the gate is known before the
// one that starts it (the register's value then, plus 1, plus periods), so the looks for the end start a few cycles
// after the start's store, and a gate of 1 period ends at the very next edge (875 ns on at 8 MHz; looks for the end set
// up after the start, in a function of their own, came too late from about 6 MHz on: 2 passes, not 1). The looks are
// assembly, rounds of four (a load, its low 16 bits, a branch not taken; on the S3 no MEMW); the time (SYSTIMER, slow
// to read) is looked at only after 16 rounds with no edge, so it never comes between a running signal's edges and the
// gate: the timeout counts from the first look at the time after the last edge. In chipsim the output changes 190 to
// 440 ns after the edge on the S3, 130 to 380 ns on the C6, at 8 MHz over 1200 gates of 1, 2 and 16 periods: a Padauk
// part's window is 625 ns there (5 of its cycles). Gate needs a unit free while it runs: 3 pins at most may count
// then.
//
// Compiled in espressif_pwm.c's object (where the chip's header defines ESP_PCNT_UNITS), not one of its own: an ESP image
// carries the SHA-256 of the whole ELF file, and an object more puts its file's name in the ELF file's symbol table.
//
// A pin the chip does not have, a fifth pin, a use before Open, and a time or count at or below 0 stop the program with
// a message (chipsharp_hardware_failure, espressif_failures.c).

#ifndef ESPRESSIF_PULSE_COUNTER_H
#define ESPRESSIF_PULSE_COUNTER_H

#include "chipsharp_hardware.h"
#include "espressif.h"

#define COUNTER_UNITS ESP_PCNT_UNITS
#define COUNTER_LIMIT 32767u                  // CNT_H_LIM: the edges between two wraps
#define COUNTER_GATE_EARLY 16u                // Gate: the edges its unit may count before its first look, at most
#define COUNTER_GATE_LEAD 64u                 // and those it keeps between a wrap and the gate's end, at least
#define COUNTER_WAKE_MICROSECONDS 1000u       // Measure looks at the wrap at least this often: 20000 edges at 20 MHz
#define COUNTER_SPIN_MICROSECONDS 50u         // and spins, interrupts masked, for the last of its window

// Unit u's registers: CONF0, CONF1, CONF2 0x0c apart, its count 4 apart (both SVDs)
#define COUNTER_CONF0(u) (*(volatile uint32_t *)(PCNT_U0_CONF0_ADDRESS + 0x0cu * (unsigned int)(u)))
#define COUNTER_CONF1(u) (*(volatile uint32_t *)(PCNT_U0_CONF1_ADDRESS + 0x0cu * (unsigned int)(u)))
#define COUNTER_CONF2(u) (*(volatile uint32_t *)(PCNT_U0_CONF2_ADDRESS + 0x0cu * (unsigned int)(u)))
#define COUNTER_COUNT(u) (*(volatile uint32_t *)(PCNT_U0_CNT_ADDRESS + 4u * (unsigned int)(u)))

// CTRL: unit u's CNT_RST (bit 2u: the counter held at 0) and CNT_PAUSE (bit 2u + 1); CLK_EN (16) forces the registers'
// clock on
#define COUNTER_CTRL_RESET(u) (1u << (2u * (unsigned int)(u)))
#define COUNTER_CTRL_PAUSE(u) (1u << (2u * (unsigned int)(u) + 1u))

// Each variable in a section of its own: on the C6's RISC-V core LLVM merges a file's static variables into one block
// (its GlobalMerge pass), which would put these with the PWM's, in every program that uses PWM, and move the PWM's; it
// merges only variables of one section.
#define COUNTER_VARIABLE(name) __attribute__((section(".bss.chipsharp_pulse_counter_" #name)))

static unsigned int counter_started COUNTER_VARIABLE(started);            // the PCNT's clock on and every unit free
static signed char counter_pin[COUNTER_UNITS] COUNTER_VARIABLE(pin);      // the pin a unit counts, or -1
static uint32_t counter_base[COUNTER_UNITS] COUNTER_VARIABLE(base);       // the edges of the wraps seen

// Unit u's channel 0 signal in the GPIO matrix
static unsigned int counter_signal(unsigned int unit)
{
    return ESP_PCNT_SIGNAL0 + 4u * unit;
}

// Gate's look at a unit's count register: its low 16 bits. On the S3's Xtensa core an L32I and an EXTUI with no MEMW
// before them (which clang puts before every volatile access), a few cycles shorter; the C6's RISC-V core has none.
static inline unsigned int counter_peek(volatile uint32_t *counter)
{
#if defined(__XTENSA__)
    unsigned int value;
    __asm__ volatile("l32i %0, %1, 0\n\textui %0, %0, 0, 16" : "=r"(value) : "r"(counter));
    return value;
#else
    return *counter & 0xffffu;
#endif
}

// Gate's two waits, in assembly so that their cycles are known: rounds of four looks at the count register, a look a
// load, its low 16 bits and a branch not taken (the S3: an L32I, an EXTUI, no MEMW; the C6: an LW, an AND), a
// round's end a decrement and a branch back; the look that finds the edge branches to the store of the output's bit
// (GPIO_OUT_W1TS or W1TC). So the output changes within a round's longest gap between two looks, a taken branch and a
// store after the edge reaches the register, whenever it comes.
#if defined(__XTENSA__)
#define COUNTER_LOOK(branch, against) \
    "l32i %[raw], %[counter], 0\n\textui %[raw], %[raw], 0, 16\n\t" branch " %[raw], %[" against "], 5f\n\t"
#define COUNTER_SET_ROUNDS "movi %[rounds], 16\n"
#define COUNTER_KEEP "mov %[value], %[raw]\n"
#define COUNTER_STORE "s32i %[bit], %[port], 0\n"
#define COUNTER_MASK
#else
#define COUNTER_LOOK(branch, against) \
    "lw %[raw], 0(%[counter])\n\tand %[raw], %[raw], %[mask]\n\t" branch " %[raw], %[" against "], 5f\n\t"
#define COUNTER_SET_ROUNDS "li %[rounds], 16\n"
#define COUNTER_KEEP "mv %[value], %[raw]\n"
#define COUNTER_STORE "sw %[bit], 0(%[port])\n"
#define COUNTER_MASK , [mask] "r"(0xffffu)
#endif

// Up to 16 rounds for a value of the register other than last, the output written right after the look that finds it:
// the value found, or last after 64 looks that found none (the caller looks at the time, then comes back).
static inline unsigned int counter_watch(volatile uint32_t *counter, unsigned int last, volatile uint32_t *port,
    unsigned int bit)
{
    unsigned int raw;
    unsigned int rounds;
    __asm__ volatile(
        COUNTER_SET_ROUNDS
        "1:\n\t"
        COUNTER_LOOK("bne", "last") COUNTER_LOOK("bne", "last")
        COUNTER_LOOK("bne", "last") COUNTER_LOOK("bne", "last")
        "addi %[rounds], %[rounds], -1\n\t"
        "bnez %[rounds], 1b\n\t"
        "j 6f\n"
        "5:\n\t"
        COUNTER_STORE
        "6:\n"
        : [raw] "=&r"(raw), [rounds] "=&r"(rounds)
        : [counter] "r"(counter), [last] "r"(last), [port] "r"(port), [bit] "r"(bit) COUNTER_MASK
        : "memory");
    return raw;
}

// Rounds of looks for a value of the register at or above goal, the output written right after the look that finds
// it: the value found. *seen is the value the last round ended with; a round that ends with another (an edge) gives 16
// rounds more, so a running signal keeps the loop until its goal; after 16 rounds without an edge the value last read,
// below goal (the caller looks at the time, then comes back).
static inline unsigned int counter_reach(volatile uint32_t *counter, unsigned int goal, unsigned int *seen,
    volatile uint32_t *port, unsigned int bit)
{
    unsigned int raw;
    unsigned int rounds;
    unsigned int value = *seen;
    __asm__ volatile(
        "j 2f\n"
        "1:\n\t"
        COUNTER_KEEP
        "2:\n\t"
        COUNTER_SET_ROUNDS
        "3:\n\t"
        COUNTER_LOOK("bgeu", "goal") COUNTER_LOOK("bgeu", "goal")
        COUNTER_LOOK("bgeu", "goal") COUNTER_LOOK("bgeu", "goal")
        "bne %[raw], %[value], 1b\n\t"
        "addi %[rounds], %[rounds], -1\n\t"
        "bnez %[rounds], 3b\n\t"
        "j 6f\n"
        "5:\n\t"
        COUNTER_STORE
        "6:\n"
        : [raw] "=&r"(raw), [rounds] "=&r"(rounds), [value] "+r"(value)
        : [counter] "r"(counter), [goal] "r"(goal), [port] "r"(port), [bit] "r"(bit) COUNTER_MASK
        : "memory");
    *seen = value;
    return raw;
}

static void counter_check_pin(chipsharp_i32 pin)
{
    if (!esp_is_pin(pin))
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: GPIO {0} cannot be a pulse counter's input: the "
            ESP_CHIP_NAME "'s are " ESP_PINS_TEXT ". (Parameter 'pin')", pin, 0, 0, 0);
    }
}

// The unit that counts pin; -1 for none (a pin of -1: a unit no pin counts).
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
    unsigned int enabled = esp_interrupts_off();
    uint32_t count = COUNTER_COUNT(unit) & 0xffffu;
    if ((PCNT_INT_RAW & (1u << unit)) != 0)
    {
        PCNT_INT_CLR = 1u << unit;
        count = COUNTER_COUNT(unit) & 0xffffu;
        counter_base[unit] += COUNTER_LIMIT;
    }

    uint32_t total = counter_base[unit] + count;
    esp_interrupts_back(enabled);
    return total;
}

// The PCNT's clock on and its registers reset: every unit held at 0, no interrupt enabled, the registers' clock forced on.
static void counter_start(void)
{
    for (int unit = 0; unit < COUNTER_UNITS; unit++)
    {
        counter_pin[unit] = -1;
    }

    esp_pcnt_clock();
    unsigned int enabled = esp_interrupts_off();
    PCNT_INT_ENA = 0;
    PCNT_CTRL |= PCNT_CTRL_CLK_EN_MASK;
    for (int unit = 0; unit < COUNTER_UNITS; unit++)
    {
        PCNT_CTRL |= COUNTER_CTRL_RESET(unit) | COUNTER_CTRL_PAUSE(unit);
    }

    esp_interrupts_back(enabled);
    counter_started = 1;
}

// Unit u set up to count the pin's edges of one kind from 0 (CONF0: the mode, and the high limit's event that wraps it,
// CONF2's CNT_H_LIM wrap edges on) and let go.
static void counter_set_up(unsigned int unit, chipsharp_i32 pin, uint32_t mode, unsigned int wrap)
{
    unsigned int enabled = esp_interrupts_off();
    PCNT_CTRL |= COUNTER_CTRL_RESET(unit) | COUNTER_CTRL_PAUSE(unit);
    COUNTER_CONF0(unit) = mode | PCNT_U0_CONF0_THR_H_LIM_EN_MASK;
    COUNTER_CONF1(unit) = 0;
    COUNTER_CONF2(unit) = PCNT_U0_CONF2_CNT_H_LIM(wrap);
    esp_connect_input(pin, counter_signal(unit));
    counter_base[unit] = 0;
    PCNT_INT_CLR = 1u << unit;
    PCNT_CTRL &= ~(COUNTER_CTRL_RESET(unit) | COUNTER_CTRL_PAUSE(unit));
    esp_interrupts_back(enabled);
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
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} cannot count: the " ESP_CHIP_NAME "'s PCNT "
            "counts 4 pins at once, and 4 others count already (PulseCounter.Close one first).", pin, 0, 0, 0);
    }

    // the pin an input: not driven (GPIO_ENABLE's bit cleared, the simple output selected again, as Pin.Input does), its
    // pad the GPIO matrix's with its input on, its pulls as they were
    ESP_GPIO(GPIO_ENABLE_W1TC, GPIO_ENABLE1_W1TC, pin) = ESP_GPIO_BIT(pin);
    ESP_GPIO_OUT_SEL(pin) = ESP_SIMPLE_GPIO_OUTPUT;
    ESP_IO_MUX(pin) = (ESP_IO_MUX(pin) & ~IO_MUX_GPIO0_MCU_SEL_MASK) | IO_MUX_GPIO0_MCU_SEL(ESP_IO_MUX_GPIO)
        | IO_MUX_GPIO0_FUN_IE_MASK;

    counter_pin[unit] = (signed char)pin;
    counter_set_up((unsigned int)unit, pin, PCNT_U0_CONF0_CH0_POS_MODE(1), COUNTER_LIMIT);
}

chipsharp_u32 ChipSharp_Runtime_PulseCounterRead(chipsharp_i32 pin)
{
    return counter_count(counter_unit(pin));
}

void ChipSharp_Runtime_PulseCounterClear(chipsharp_i32 pin)
{
    unsigned int unit = counter_unit(pin);
    unsigned int enabled = esp_interrupts_off();
    PCNT_CTRL |= COUNTER_CTRL_RESET(unit);
    PCNT_INT_CLR = 1u << unit;
    counter_base[unit] = 0;
    PCNT_CTRL &= ~COUNTER_CTRL_RESET(unit);
    esp_interrupts_back(enabled);
}

chipsharp_i32 ChipSharp_Runtime_PulseCounterMeasure(chipsharp_i32 pin, chipsharp_i32 microseconds)
{
    unsigned int unit = counter_unit(pin);
    if (microseconds <= 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: PulseCounter.Measure's time is {0} us: it must be "
            "above 0. (Parameter 'microseconds')", microseconds, 0, 0, 0);
    }

    // the start: SYSTIMER and the count read together, interrupts masked
    unsigned int enabled = esp_interrupts_off();
    unsigned long long end = chipsharp_esp_ticks();
    uint32_t first = counter_count(unit);
    esp_interrupts_back(enabled);
    end += (unsigned long long)(unsigned int)microseconds * ESP_TICKS_PER_MICROSECOND;

    // asleep but for the last 50 us, waking every millisecond for the wrap
    for (;;)
    {
        unsigned long long now = chipsharp_esp_ticks();
        unsigned long long spin = (unsigned long long)COUNTER_SPIN_MICROSECONDS * ESP_TICKS_PER_MICROSECOND;
        if (now + spin >= end)
        {
            break;
        }

        unsigned long long sleep = (end - now - spin) / ESP_TICKS_PER_MICROSECOND;
        ChipSharp_Runtime_DelayMicroseconds((chipsharp_i32)(sleep < COUNTER_WAKE_MICROSECONDS ? sleep
            : COUNTER_WAKE_MICROSECONDS));
        (void)counter_count(unit);
    }

    enabled = esp_interrupts_off();
    while (chipsharp_esp_ticks() < end)
    {
    }

    uint32_t last = counter_count(unit);
    esp_interrupts_back(enabled);
    return (chipsharp_i32)(last - first);
}

// Gate's state, with interrupts masked: the count of falling edges followed from the unit's register alone (a value below
// the one before is a wrap, 32767 edges on), and the time (SYSTIMER's ticks) only after 16 rounds of looks with no
// edge.
struct counter_gate
{
    volatile uint32_t *counter;      // the unit's count register
    unsigned int raw;                // its value when last read
    uint32_t count;                  // the falling edges then
    int fresh;                       // an edge since the time was last looked at
    unsigned long long edge;         // SYSTIMER at the first look at the time after the last edge
    unsigned long long limit;        // the timeout, in SYSTIMER's ticks
    unsigned int wrap;               // the unit's wrap: the register goes 0 to wrap - 1 (counter_gate_wrap)
};

// The gate's unit's wrap (its CNT_H_LIM): 32767 edges, or a few fewer when the gate's end would come at or just after
// a wrap. The end is a value of the register when no wrap comes before it (counter_gate_run's looks); after one, it is
// waited for wrap by wrap (counter_gate_at), and the looks that see a wrap are slower than the end's (the time is
// looked at after each): an end a few edges after a wrap came a period or two late at 8 MHz. So the end is kept
// COUNTER_GATE_LEAD edges after the last wrap before it, whatever the unit counted before the gate's first look (up to
// COUNTER_GATE_EARLY edges).
static unsigned int counter_gate_wrap(uint32_t periods)
{
    unsigned int wrap = COUNTER_LIMIT;
    while (periods + 1u + COUNTER_GATE_EARLY >= wrap
        && ((periods + 1u) % wrap < COUNTER_GATE_LEAD || (periods + 1u) % wrap + COUNTER_GATE_EARLY >= wrap))
    {
        wrap--;
    }

    return wrap;
}

// After a round with no edge: 0 once there has been no edge for the timeout.
static int counter_gate_waiting(struct counter_gate *gate)
{
    unsigned long long now = chipsharp_esp_ticks();
    if (gate->fresh)
    {
        gate->fresh = 0;
        gate->edge = now;
        return 1;
    }

    return now - gate->edge <= gate->limit;
}

// The gate's start, and its end too when the register reaches it before its next wrap. The output set at the next
// falling edge the looks see (counter_watch): the register read once right before them (an edge before that, while the
// gate was set up, is not the gate's). The edge that ends the gate is known before that one: the register's value
// before it, plus 1, plus periods. The unit was reset to 0 just before, so for a gate shorter than its wrap (some 32700
// edges: counter_gate_wrap) that is a value of the register itself, and the looks for it (counter_reach) start a few
// cycles after the start's store, whatever the signal's speed (a gate of 1 period on an 8 MHz part: its end 875 ns
// after its start). 2 when the output is set and cleared; 1 when it is set and its end is beyond the wrap
// (counter_gate_at waits for it, the count of the first edge in *first); 0 after no edge for the timeout.
__attribute__((noinline)) static int counter_gate_run(struct counter_gate *gate, volatile uint32_t *set,
    volatile uint32_t *clear, unsigned int bit, uint32_t periods, uint32_t *first)
{
    volatile uint32_t *counter = gate->counter;
    unsigned int last = counter_peek(counter);
    unsigned int goal = periods < gate->wrap - 1u - last ? last + 1u + periods : 0u;
    unsigned int raw;
    while ((raw = counter_watch(counter, last, set, bit)) == last)
    {
        if (!counter_gate_waiting(gate))
        {
            return 0;
        }
    }

    if (goal == 0)
    {
        gate->raw = raw;
        gate->count = raw;
        gate->fresh = 1;
        *first = last + 1u;
        return 1;
    }

    // the end: seen starts at the value before the start's edge, so the first round finds that edge and the timeout
    // counts from it
    unsigned int seen = last;
    for (;;)
    {
        unsigned int before = seen;
        if (counter_reach(counter, goal, &seen, clear, bit) >= goal)
        {
            return 2;
        }

        if (seen != before)
        {
            gate->fresh = 1;
        }
        else if (!counter_gate_waiting(gate))
        {
            return 0;
        }
    }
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
        if (left < gate->wrap - last)
        {
            // within reach: the register's own value, looked for as counter_gate_run does
            unsigned int goal = last + left;
            unsigned int seen = last;
            for (;;)
            {
                unsigned int before = seen;
                if (counter_reach(counter, goal, &seen, port, bit) >= goal)
                {
                    return 1;
                }

                if (seen != before)
                {
                    gate->fresh = 1;
                }
                else if (!counter_gate_waiting(gate))
                {
                    return 0;
                }
            }
        }

        // beyond the next wrap: the edges up to it
        for (;;)
        {
            unsigned int raw = counter_peek(counter);
            if (raw != last)
            {
                gate->count += raw > last ? raw - last : raw + gate->wrap - last;
                gate->raw = raw;
                gate->fresh = 1;
                if (raw < last)
                {
                    break;
                }

                last = raw;
            }
            else if (!counter_gate_waiting(gate))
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
    if (!esp_is_pin(output) || output == pin)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: GPIO {0} cannot be the gate's output: it must be "
            "one of " ESP_PINS_TEXT ", not the counted pin. (Parameter 'output')", output, 0, 0, 0);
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
            "it runs, and 4 pins count already: the " ESP_CHIP_NAME "'s PCNT has 4 units (PulseCounter.Close one first).",
            0, 0, 0, 0);
    }

    ChipSharp_Runtime_PinWrite(output, 0);
    ChipSharp_Runtime_PinOutput(output);
    volatile uint32_t *set = &ESP_GPIO(GPIO_OUT_W1TS, GPIO_OUT1_W1TS, output);
    volatile uint32_t *clear = &ESP_GPIO(GPIO_OUT_W1TC, GPIO_OUT1_W1TC, output);
    unsigned int bit = ESP_GPIO_BIT(output);

    // the unit counts the pin's falling edges (NEG_MODE 1), from 0, wrapping where counter_gate_wrap says
    unsigned int wrap = counter_gate_wrap((uint32_t)periods);
    unsigned int enabled = esp_interrupts_off();
    counter_set_up((unsigned int)unit, pin, PCNT_U0_CONF0_CH0_NEG_MODE(1), wrap);
    struct counter_gate gate;
    gate.counter = &COUNTER_COUNT(unit);
    gate.limit = (unsigned long long)(unsigned int)timeout * ESP_TICKS_PER_MICROSECOND;
    gate.fresh = 1;
    gate.edge = 0;
    gate.wrap = wrap;

    // the output high at the next falling edge the gate sees, low at the periods-th after it
    uint32_t first = 0;
    int run = counter_gate_run(&gate, set, clear, bit, (uint32_t)periods, &first);
    int done = run == 2 || (run == 1 && counter_gate_at(&gate, first + (uint32_t)periods, clear, bit));
    *clear = bit;
    PCNT_CTRL |= COUNTER_CTRL_RESET(unit) | COUNTER_CTRL_PAUSE(unit);
    ESP_IN_SEL(counter_signal((unsigned int)unit)) = ESP_PCNT_INPUT_LOW | ESP_IN_SEL_MATRIX;
    PCNT_INT_CLR = 1u << unit;
    esp_interrupts_back(enabled);
    return done;
}

void ChipSharp_Runtime_PulseCounterClose(chipsharp_i32 pin)
{
    int unit = counter_find(pin);
    if (unit < 0 || pin < 0)
    {
        return;
    }

    unsigned int enabled = esp_interrupts_off();
    PCNT_CTRL |= COUNTER_CTRL_RESET(unit) | COUNTER_CTRL_PAUSE(unit);
    ESP_IN_SEL(counter_signal((unsigned int)unit)) = ESP_PCNT_INPUT_LOW | ESP_IN_SEL_MATRIX;
    counter_pin[unit] = -1;
    esp_interrupts_back(enabled);
}

#endif
