// ChipSharp runtime of an ESP-IDF build on the Xtensa chips (the runtime "espidf-xtensa"): pulse counters,
// ChipSharp.Hardware.PulseCounter, on the PCNT, in a program that uses Wifi (Wi-Fi wave 2, piece E2b), on the ESP32-S3 and
// the classic ESP32. The freestanding drivers on ESP-IDF, with their behaviour, pins and messages: the S3's
// src/ChipSharp.Runtime.Espressif/espressif_pulse_counter.h and the ESP32's src/ChipSharp.Runtime.Esp32/
// esp32_pulse_counter.h, which are one design (the S3's file says so: "the ESP32's ... but for their number and CTRL's
// CLK_EN"); this file is the S3's, with each chip's data. Why ChipSharp's own register code and not ESP-IDF's PCNT
// driver, and what stays ESP-IDF's: espidf_peripherals.h (the driver's pcnt_unit_get_count and pcnt_unit_clear_count take a
// spinlock and its units come from ESP-IDF's heap: esp_driver_pcnt/src/pulse_cnt.c, pcnt_new_unit's heap_caps_calloc).
//
//   ChipSharp_Runtime_PulseCounterOpen     a unit counts the pin's rising edges from 0
//   ChipSharp_Runtime_PulseCounterRead     the count, 32 bits (below)
//   ChipSharp_Runtime_PulseCounterClear    the count back to 0
//   ChipSharp_Runtime_PulseCounterMeasure  the edges in a window esp_timer times
//   ChipSharp_Runtime_PulseCounterGate     an output high for an exact number of the signal's periods
//   ChipSharp_Runtime_PulseCounterClose    the unit free again
//
// The PCNT (the S3's TRM v1.8, chapter 38; the ESP32's TRM v5, chapter 23): 8 units on the ESP32, 4 on the S3 (ESP-IDF
// v6.1.1's esp_hal_pcnt/<chip>/include/hal/pcnt_ll.h PCNT_LL_UNITS_PER_INST), each a 16-bit counter with two channels; a
// channel's signal input reads any pin through the GPIO matrix (unit u's channel 0: PCNT_SIG_CH0_IN<u>_IDX,
// soc/<chip>/include/soc/gpio_sig_map.h: the ESP32's 39, 43, 47, 51, 55, 71, 75, 79, the S3's 33, 37, 41, 45), so any pin
// counts ("pinFunctions"."pulseCounter"), 8 or 4 at once ("pulseCounter"). Its registers are ESP-IDF's pcnt_dev_t
// (soc/<chip>/register/soc/pcnt_struct.h: conf_unit[u].conf0-2, cnt_unit[u], int_raw, int_ena, int_clr, ctrl, the same
// names on both chips) with the bits of soc/<chip>/register/soc/pcnt_reg.h; its clock and reset under ESP-IDF's lock
// (pcnt_ll_enable_bus_clock and pcnt_ll_reset_register in PERIPH_RCC_ATOMIC: PCR_PCNT_CONF on the C6, SYSTEM_PERIP_CLK_EN0 bit 10 on the S3,
// DPORT_PERIP_CLK_EN's PCNT bit on the ESP32, both shared with ESP-IDF's drivers on core 0).
//
// A unit as the freestanding builds set it: channel 0 adds 1 at each rising edge (POS_MODE 1), whatever its control input;
// the input filter off. The PCNT samples its inputs on APB_CLK's edges (the ESP32's TRM 23.2.2), which ESP-IDF runs at
// 80 MHz (the freestanding builds at the crystal's 40 MHz): 40 MHz in theory, about 20 MHz with each half two APB cycles
// long, twice the freestanding builds' rate.
//
// 32 bits from 16: the counter wraps at CNT_H_LIM 32767 (THR_H_LIM_EN), setting the unit's bit of INT_RAW, which each
// call folds into the unit's base; one wrap is remembered, not two, so a program calls PulseCounter for the pin at least
// once every 32767 edges. No interrupt does it, as in the freestanding builds.
//
// Measure's window is esp_timer's (its microseconds, 16 ticks each here as in espidf_peripherals.h: espidf_ticks), where
// the freestanding S3 has SYSTIMER's 16 ticks a microsecond and the ESP32 CCOUNT's cycles: the count is read right after
// a read of esp_timer finds the window's end, with this core's interrupts off, so the window is exact to a microsecond;
// between its ends it sleeps (Timing's delays), waking every millisecond for the wrap.
//
// Gate as the S3's: a unit no pin counts, for the time it runs, counts the pin's falling edges (NEG_MODE 1), polled with
// this core's interrupts off: the output set (GPIO_OUT_W1TS, or W1TS1 for GPIO 32 and up) at the first falling edge it
// sees, cleared (W1TC) once periods more are counted, the store right after the look that sees the edge; the looks are
// assembly, rounds of four (an L32I, an EXTUI, a branch not taken, no MEMW), run from IRAM (IRAM_ATTR, ESP-IDF's
// esp_attr.h), not from the flash through the cache, so that their cycles are known; the time (esp_timer, slow to read)
// is looked at only after 16 rounds with no edge, so the timeout counts from the first look at the time after the last
// edge. Interrupts off holds off this core's level-1 to level-3 interrupts (the program's events, FreeRTOS's tick here),
// not core 0's, where Wi-Fi runs. Gate needs a unit free while it runs: 7 pins at most may count then on the ESP32, 3 on
// the S3.
//
// In Espressif's QEMU neither machine has a PCNT (the esp32 machine maps an unimplemented device over it, which reads 0:
// hw/xtensa/esp32.c, esp32_soc_add_unimp_device(sys_mem, "esp32.pcnt", ...), hw/misc/unimp.c; the esp32s3 machine maps
// nothing of it): a count reads 0, Measure gives 0 after its window, and Gate is false after its timeout. Nothing waits
// for the PCNT without a time limit.
//
// A pin the chip does not have, a pin more than the units, a use before Open, and a time or count at or below 0 stop the
// program with the freestanding build's message (chipsharp_hardware_failure, espressif_failures.c).

#include <stdint.h>
#include "sdkconfig.h"
#include "esp_attr.h"
#include "esp_private/periph_ctrl.h"
#include "soc/gpio_sig_map.h"
#include "soc/gpio_pins.h"
#include "soc/pcnt_reg.h"
#include "soc/pcnt_struct.h"
#include "hal/pcnt_ll.h"
#include "espidf_peripherals.h"

#if CONFIG_IDF_TARGET_ESP32
#define COUNTER_UNITS 8
#define COUNTER_UNITS_TEXT "8"
// the gate's output must drive (esp32_pulse_counter.h's message)
#define COUNTER_OUTPUT_TEXT "a pin that can drive (" ESPIDF_OUTPUTS_TEXT ")"
#else
#define COUNTER_UNITS 4
#define COUNTER_UNITS_TEXT "4"
#define COUNTER_OUTPUT_TEXT "one of " ESPIDF_PINS_TEXT
#endif

#define COUNTER_LIMIT 32767u                  // CNT_H_LIM: the edges between two wraps
#define COUNTER_GATE_EARLY 16u                // Gate: the edges its unit may count before its first look, at most
#define COUNTER_GATE_LEAD 64u                 // and those it keeps between a wrap and the gate's end, at least
#define COUNTER_WAKE_MICROSECONDS 1000u       // Measure looks at the wrap at least this often
#define COUNTER_SPIN_MICROSECONDS 50u         // and spins, interrupts off, for the last of its window

// Unit u's registers (pcnt_struct.h)
#define COUNTER_CONF0(u) (PCNT.conf_unit[(u)].conf0.val)
#define COUNTER_CONF1(u) (PCNT.conf_unit[(u)].conf1.val)
#define COUNTER_CONF2(u) (PCNT.conf_unit[(u)].conf2.val)
#define COUNTER_COUNT(u) (PCNT.cnt_unit[(u)].val)

// CONF0's channel 0 modes (2 bits each: 1 adds at the edge) and CONF2's high limit (pcnt_reg.h, unit 0's names: every
// unit's fields are at the same bits)
#define COUNTER_POS_MODE(mode) ((uint32_t)(mode) << PCNT_CH0_POS_MODE_U0_S)
#define COUNTER_NEG_MODE(mode) ((uint32_t)(mode) << PCNT_CH0_NEG_MODE_U0_S)
#define COUNTER_H_LIM(limit) (((uint32_t)(limit) & PCNT_CNT_H_LIM_U0) << PCNT_CNT_H_LIM_U0_S)

// CTRL: unit u's counter reset (bit 2u: the counter held at 0; the ESP32's PCNT_PLUS_CNT_RST_U0, the S3's
// PCNT_PULSE_CNT_RST_U0) and CNT_PAUSE (bit 2u + 1); CLK_EN (16) forces the registers' clock on
#define COUNTER_CTRL_RESET(u) (1u << (2u * (unsigned int)(u)))
#define COUNTER_CTRL_PAUSE(u) (1u << (2u * (unsigned int)(u) + 1u))

// Unit u's channel 0 signal in the GPIO matrix
static const unsigned char counter_signals[COUNTER_UNITS] =
{
    PCNT_SIG_CH0_IN0_IDX, PCNT_SIG_CH0_IN1_IDX, PCNT_SIG_CH0_IN2_IDX, PCNT_SIG_CH0_IN3_IDX,
#if COUNTER_UNITS > 4
    PCNT_SIG_CH0_IN4_IDX, PCNT_SIG_CH0_IN5_IDX, PCNT_SIG_CH0_IN6_IDX, PCNT_SIG_CH0_IN7_IDX,
#endif
};

static unsigned int counter_started;               // the PCNT's clock on and every unit free
static signed char counter_pin[COUNTER_UNITS];      // the pin a unit counts, or -1
static uint32_t counter_base[COUNTER_UNITS];        // the edges of the wraps seen

static unsigned int counter_signal(unsigned int unit)
{
    return counter_signals[unit];
}

// A unit let go: its channel 0 reads the GPIO matrix's constant low input (soc/<chip>/include/soc/gpio_pins.h
// GPIO_MATRIX_CONST_ZERO_INPUT, the ESP32's 0x30, the S3's 0x3c)
static void counter_disconnect(unsigned int unit)
{
#if CONFIG_IDF_TARGET_ARCH_RISCV
    espidf_connect_input((int)GPIO_MATRIX_CONST_ZERO_INPUT, counter_signal(unit)); // the C6's 0x3c (D2)
#else
    GPIO.func_in_sel_cfg[counter_signal(unit)].val = GPIO_MATRIX_CONST_ZERO_INPUT | ESPIDF_IN_SEL_MATRIX;
#endif
}

// Gate's look at a unit's count register: an L32I and an EXTUI of its low 16 bits, with no MEMW before them; on the RISC-V
// chips (the C6: D2) a load and its low 16 bits, as the freestanding espressif_pulse_counter.h has them
static inline __attribute__((always_inline)) unsigned int counter_peek(volatile uint32_t *counter)
{
#if CONFIG_IDF_TARGET_ARCH_RISCV
    return *counter & 0xffffu;
#else
    unsigned int value;
    __asm__ volatile("l32i %0, %1, 0\n\textui %0, %0, 0, 16" : "=r"(value) : "r"(counter));
    return value;
#endif
}

// Gate's two waits, in assembly so that their cycles are known: rounds of four looks at the count register, a look an
// L32I, an EXTUI of the low 16 bits and a branch not taken, a round's end a decrement and a branch back; the look that
// finds the edge branches to the store of the output's bit (GPIO_OUT_W1TS or W1TC). So the output changes within a
// round's longest gap between two looks, a taken branch and a store after the edge reaches the register.
#if CONFIG_IDF_TARGET_ARCH_RISCV
// The RISC-V chips' (the C6's: D2): an LW, an AND with 0xffff, a branch, as the freestanding espressif_pulse_counter.h's
#define COUNTER_LOOK(branch, against) \
    "lw %[raw], 0(%[counter])\n\tand %[raw], %[raw], %[mask]\n\t" branch " %[raw], %[" against "], 5f\n\t"
#define COUNTER_SET_ROUNDS "li %[rounds], 16\n"
#define COUNTER_KEEP "mv %[value], %[raw]\n"
#define COUNTER_STORE "sw %[bit], 0(%[port])\n"
#define COUNTER_MASK , [mask] "r"(0xffffu)
#else
#define COUNTER_LOOK(branch, against) \
    "l32i %[raw], %[counter], 0\n\textui %[raw], %[raw], 0, 16\n\t" branch " %[raw], %[" against "], 5f\n\t"
#define COUNTER_SET_ROUNDS "movi %[rounds], 16\n"
#define COUNTER_KEEP "mov %[value], %[raw]\n"
#define COUNTER_STORE "s32i %[bit], %[port], 0\n"
#define COUNTER_MASK
#endif

// Up to 16 rounds for a value of the register other than last, the output written right after the look that finds it:
// the value found, or last after 64 looks that found none (the caller looks at the time, then comes back).
static inline __attribute__((always_inline)) unsigned int counter_watch(volatile uint32_t *counter, unsigned int last,
    volatile uint32_t *port, unsigned int bit)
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
static inline __attribute__((always_inline)) unsigned int counter_reach(volatile uint32_t *counter, unsigned int goal,
    unsigned int *seen, volatile uint32_t *port, unsigned int bit)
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
    if (!espidf_is_pin(pin))
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: GPIO {0} cannot be a pulse counter's input: the "
            ESPIDF_CHIP_NAME "'s are " ESPIDF_PINS_TEXT ". (Parameter 'pin')", pin, 0, 0, 0);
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

// The count of unit u, with interrupts off: a wrap whose INT_RAW bit is set is added to the base first (the counter read
// again after the bit is seen, so a wrap between the two reads is never half counted).
static uint32_t counter_count(unsigned int unit)
{
    unsigned int ps = espidf_interrupts_off();
    uint32_t count = COUNTER_COUNT(unit) & 0xffffu;
    if ((PCNT.int_raw.val & (1u << unit)) != 0)
    {
        PCNT.int_clr.val = 1u << unit;
        count = COUNTER_COUNT(unit) & 0xffffu;
        counter_base[unit] += COUNTER_LIMIT;
    }

    uint32_t total = counter_base[unit] + count;
    espidf_interrupts_back(ps);
    return total;
}

// The PCNT's clock on and its registers reset, under ESP-IDF's lock: every unit held at 0, no interrupt enabled, the
// registers' clock forced on.
static void counter_start(void)
{
    for (int unit = 0; unit < COUNTER_UNITS; unit++)
    {
        counter_pin[unit] = -1;
    }

    PERIPH_RCC_ATOMIC()
    {
        pcnt_ll_enable_bus_clock(0, true);
        pcnt_ll_reset_register(0);
    }

    unsigned int ps = espidf_interrupts_off();
    PCNT.int_ena.val = 0;
    PCNT.ctrl.val |= PCNT_CLK_EN;
    for (int unit = 0; unit < COUNTER_UNITS; unit++)
    {
        PCNT.ctrl.val |= COUNTER_CTRL_RESET(unit) | COUNTER_CTRL_PAUSE(unit);
    }

    espidf_interrupts_back(ps);
    counter_started = 1;
}

// Unit u set up to count the pin's edges of one kind from 0 (CONF0: the mode, and the high limit's event that wraps it,
// CONF2's CNT_H_LIM wrap edges on) and let go.
static void counter_set_up(unsigned int unit, chipsharp_i32 pin, uint32_t mode, unsigned int wrap)
{
    unsigned int ps = espidf_interrupts_off();
    PCNT.ctrl.val |= COUNTER_CTRL_RESET(unit) | COUNTER_CTRL_PAUSE(unit);
    COUNTER_CONF0(unit) = mode | PCNT_THR_H_LIM_EN_U0;
    COUNTER_CONF1(unit) = 0;
    COUNTER_CONF2(unit) = COUNTER_H_LIM(wrap);
    espidf_connect_input(pin, counter_signal(unit));
    counter_base[unit] = 0;
    PCNT.int_clr.val = 1u << unit;
    PCNT.ctrl.val &= ~(COUNTER_CTRL_RESET(unit) | COUNTER_CTRL_PAUSE(unit));
    espidf_interrupts_back(ps);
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
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} cannot count: the " ESPIDF_CHIP_NAME "'s "
            "PCNT counts " COUNTER_UNITS_TEXT " pins at once, and " COUNTER_UNITS_TEXT " others count already "
            "(PulseCounter.Close one first).", pin, 0, 0, 0);
    }

    // the pin an input: not driven (GPIO_ENABLE's bit cleared, the simple output selected again on a pin that can drive,
    // as Pin.Input does), its pad the GPIO matrix's with its input on (an ESP32 RTC pad given to the IO MUX first), its
    // pulls as they were
    gpio_ll_output_disable(&GPIO, (uint32_t)pin);
    if (espidf_is_output_pin(pin))
    {
        GPIO.func_out_sel_cfg[pin].val = SIG_GPIO_OUT_IDX;
    }

#if CONFIG_IDF_TARGET_ESP32
    if (rtc_io_num_map[pin] >= 0)
    {
        rtcio_ll_function_select(rtc_io_num_map[pin], RTCIO_LL_FUNC_DIGITAL);
    }
#endif
    gpio_ll_func_sel(&GPIO, (uint8_t)pin, PIN_FUNC_GPIO);
    gpio_ll_input_enable(&GPIO, (uint32_t)pin);

    counter_pin[unit] = (signed char)pin;
    counter_set_up((unsigned int)unit, pin, COUNTER_POS_MODE(1), COUNTER_LIMIT);
}

chipsharp_u32 ChipSharp_Runtime_PulseCounterRead(chipsharp_i32 pin)
{
    return counter_count(counter_unit(pin));
}

void ChipSharp_Runtime_PulseCounterClear(chipsharp_i32 pin)
{
    unsigned int unit = counter_unit(pin);
    unsigned int ps = espidf_interrupts_off();
    PCNT.ctrl.val |= COUNTER_CTRL_RESET(unit);
    PCNT.int_clr.val = 1u << unit;
    counter_base[unit] = 0;
    PCNT.ctrl.val &= ~COUNTER_CTRL_RESET(unit);
    espidf_interrupts_back(ps);
}

chipsharp_i32 ChipSharp_Runtime_PulseCounterMeasure(chipsharp_i32 pin, chipsharp_i32 microseconds)
{
    unsigned int unit = counter_unit(pin);
    if (microseconds <= 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: PulseCounter.Measure's time is {0} us: it must be "
            "above 0. (Parameter 'microseconds')", microseconds, 0, 0, 0);
    }

    // the start: esp_timer and the count read together, interrupts off
    unsigned int ps = espidf_interrupts_off();
    unsigned long long end = espidf_ticks();
    uint32_t first = counter_count(unit);
    espidf_interrupts_back(ps);
    end += (unsigned long long)(unsigned int)microseconds * ESPIDF_TICKS_PER_MICROSECOND;

    // asleep but for the last 50 us, waking every millisecond for the wrap
    for (;;)
    {
        unsigned long long now = espidf_ticks();
        unsigned long long spin = (unsigned long long)COUNTER_SPIN_MICROSECONDS * ESPIDF_TICKS_PER_MICROSECOND;
        if (now + spin >= end)
        {
            break;
        }

        unsigned long long sleep = (end - now - spin) / ESPIDF_TICKS_PER_MICROSECOND;
        ChipSharp_Runtime_DelayMicroseconds((chipsharp_i32)(sleep < COUNTER_WAKE_MICROSECONDS ? sleep
            : COUNTER_WAKE_MICROSECONDS));
        (void)counter_count(unit);
    }

    ps = espidf_interrupts_off();
    while (espidf_ticks() < end)
    {
    }

    uint32_t last = counter_count(unit);
    espidf_interrupts_back(ps);
    return (chipsharp_i32)(last - first);
}

// Gate's state, with interrupts off: the count of falling edges followed from the unit's register alone (a value below
// the one before is a wrap), and the time (esp_timer's ticks) only after 16 rounds of looks with no edge.
struct counter_gate
{
    volatile uint32_t *counter;      // the unit's count register
    unsigned int raw;                // its value when last read
    uint32_t count;                  // the falling edges then
    int fresh;                       // an edge since the time was last looked at
    unsigned long long edge;         // esp_timer at the first look at the time after the last edge
    unsigned long long limit;        // the timeout, in ticks
    unsigned int wrap;               // the unit's wrap: the register goes 0 to wrap - 1 (counter_gate_wrap)
};

// The gate's unit's wrap (its CNT_H_LIM): 32767 edges, or a few fewer when the gate's end would come at or just after
// a wrap (the freestanding builds' counter_gate_wrap, which says why).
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
static IRAM_ATTR int counter_gate_waiting(struct counter_gate *gate)
{
    unsigned long long now = espidf_ticks();
    if (gate->fresh)
    {
        gate->fresh = 0;
        gate->edge = now;
        return 1;
    }

    return now - gate->edge <= gate->limit;
}

// The gate's start, and its end too when the register reaches it before its next wrap (the freestanding builds'
// counter_gate_run): 2 when the output is set and cleared; 1 when it is set and its end is beyond the wrap
// (counter_gate_at waits for it, the count of the first edge in *first); 0 after no edge for the timeout.
__attribute__((noinline)) static IRAM_ATTR int counter_gate_run(struct counter_gate *gate, volatile uint32_t *set,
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
__attribute__((noinline)) static IRAM_ATTR int counter_gate_at(struct counter_gate *gate, uint32_t target,
    volatile uint32_t *port, unsigned int bit)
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
    if (!espidf_is_output_pin(output) || output == pin)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: GPIO {0} cannot be the gate's output: it must be "
            COUNTER_OUTPUT_TEXT ", not the counted pin. (Parameter 'output')", output, 0, 0, 0);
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
            "it runs, and " COUNTER_UNITS_TEXT " pins count already: the " ESPIDF_CHIP_NAME "'s PCNT has "
            COUNTER_UNITS_TEXT " units (PulseCounter.Close one first).", 0, 0, 0, 0);
    }

    ChipSharp_Runtime_PinWrite(output, 0);
    ChipSharp_Runtime_PinOutput(output);
#if CONFIG_IDF_TARGET_ARCH_RISCV
    // the C6's 31 pins are in one bank: GPIO_OUT_W1TS and W1TC alone (D2)
    volatile uint32_t *set = (volatile uint32_t *)&GPIO.out_w1ts;
    volatile uint32_t *clear = (volatile uint32_t *)&GPIO.out_w1tc;
#else
    volatile uint32_t *set = output < 32 ? (volatile uint32_t *)&GPIO.out_w1ts : (volatile uint32_t *)&GPIO.out1_w1ts.val;
    volatile uint32_t *clear = output < 32 ? (volatile uint32_t *)&GPIO.out_w1tc : (volatile uint32_t *)&GPIO.out1_w1tc.val;
#endif
    unsigned int bit = 1u << ((unsigned int)output & 31u);

    // the unit counts the pin's falling edges (NEG_MODE 1), from 0, wrapping where counter_gate_wrap says
    unsigned int wrap = counter_gate_wrap((uint32_t)periods);
    unsigned int ps = espidf_interrupts_off();
    counter_set_up((unsigned int)unit, pin, COUNTER_NEG_MODE(1), wrap);
    struct counter_gate gate;
    gate.counter = &COUNTER_COUNT(unit);
    gate.limit = (unsigned long long)(unsigned int)timeout * ESPIDF_TICKS_PER_MICROSECOND;
    gate.fresh = 1;
    gate.edge = 0;
    gate.wrap = wrap;

    // the output high at the next falling edge the gate sees, low at the periods-th after it
    uint32_t first = 0;
    int run = counter_gate_run(&gate, set, clear, bit, (uint32_t)periods, &first);
    int done = run == 2 || (run == 1 && counter_gate_at(&gate, first + (uint32_t)periods, clear, bit));
    *clear = bit;
    PCNT.ctrl.val |= COUNTER_CTRL_RESET(unit) | COUNTER_CTRL_PAUSE(unit);
    counter_disconnect((unsigned int)unit);
    PCNT.int_clr.val = 1u << unit;
    espidf_interrupts_back(ps);
    return done;
}

void ChipSharp_Runtime_PulseCounterClose(chipsharp_i32 pin)
{
    int unit = counter_find(pin);
    if (unit < 0 || pin < 0)
    {
        return;
    }

    unsigned int ps = espidf_interrupts_off();
    PCNT.ctrl.val |= COUNTER_CTRL_RESET(unit) | COUNTER_CTRL_PAUSE(unit);
    counter_disconnect((unsigned int)unit);
    counter_pin[unit] = -1;
    espidf_interrupts_back(ps);
}
