// ChipSharp runtime for the Raspberry Pi RP2350: pulse counters (ChipSharp.Hardware.PulseCounter), on PIO2.
// rp2040_pulse_counter.c on the RP2350's PIO2, which nothing else of ChipSharp uses (Bitstream takes PIO0 and PIO1:
// rp2350_bitstream.c), at its clock (150 MHz), RESETS bit (13) and GPIO function (8: datasheet 9.4), its pads'
// isolation cleared once a pin is set up (rp2350_chip.h), and its TIMER0 (microseconds). The PIO is the RP2040's for all
// this file uses (datasheet 11: the same registers and instructions; SHIFTCTRL's IN_COUNT 0, as at reset, leaves every
// pin visible to WAIT PIN), and so are the programs:
//
//   c+0  wait 0 pin 0      a counter: the pin low (PINCTRL's IN_BASE is the pin)
//   c+1  wait 1 pin 0      then high: a rising edge
//   c+2  jmp x--, c+0      X less 1; the count is 0 - X, read by a forced IN X, 32 (autopush at 32 bits), cleared by a
//                          forced SET X, 0; "momentarily interrupting other execution" (datasheet 11.2.2), a WAIT goes on
//
//   g+0  pull block        Gate, on a state machine no pin counts with: periods - 1, from the TX FIFO
//   g+1  mov y, osr
//   g+2  wait 1 pin 0      the pin high, then
//   g+3  wait 0 pin 0      low: a falling edge
//   g+4  set pins, 1       the output high (SET_BASE is the output), a few cycles of 6.7 ns after the edge
//   g+5  wait 1 pin 0
//   g+6  wait 0 pin 0      each falling edge after it
//   g+7  jmp y--, g+5      periods of them
//   g+8  set pins, 0       the output low
//   g+9  push block        done (the wrap goes back to g+0)
//
// A counter's edge takes three cycles: each half of the signal must last two (37 MHz in theory). PIO2's 4 state
// machines are the counters ("pulseCounter": 4), from 3 down; Gate needs one of them free while it runs. Measure reads
// the count right after TIMER0 ticks over at each end of the window, with the runtime's interrupts masked; in between
// it sleeps (Timing's delays). Gate waits for the push, watching the count of the counted pin and TIMER0: when the
// count stands still for the timeout it stops the state machine and forces the output low; then the output is a plain
// output again (SIO's, low).
//
// A pin the chip does not have, a fifth pin, a use before Open, and a time or count at or below 0 stop the program
// with a message (chipsharp_hardware_failure, armv7m_console_failures.c).

#include "rp2350_chip.h"

#define RESET_PIO2 (1u << 13) // datasheet 7.5, RESET: PIO0 bit 11, PIO1 12, PIO2 13
#define FUNCTION_PIO2 8u       // GPIOn_CTRL's FUNCSEL (datasheet 9.4, Table 677)
#define PIN_COUNT RP2350_PIN_COUNT

// PIO2's registers (datasheet 11.7), each state machine's 0x18 after the one before
#define PIO2_CTRL 0x50400000u
#define PIO2_FSTAT 0x50400004u
#define PIO2_FDEBUG 0x50400008u
#define PIO2_TXF0 0x50400010u
#define PIO2_RXF0 0x50400020u
#define PIO2_INSTR_MEM0 0x50400048u
#define PIO2_SM0_CLKDIV 0x504000c8u
#define PIO2_SM0_EXECCTRL 0x504000ccu
#define PIO2_SM0_SHIFTCTRL 0x504000d0u
#define PIO2_SM0_INSTR 0x504000d8u
#define PIO2_SM0_PINCTRL 0x504000dcu
#define SM_STRIDE 0x18u
#define SM(sm, first) ((first) + SM_STRIDE * (unsigned int)(sm))

#define CTRL_SM_ENABLE(sm) (1u << (sm))
#define CTRL_SM_RESTART(sm) (1u << (4 + (sm)))
#define CTRL_CLKDIV_RESTART(sm) (1u << (8 + (sm)))
#define FSTAT_RXEMPTY(sm) (1u << (8 + (sm)))
#define FDEBUG_ALL(sm) (0x01010101u << (sm))
// EXECCTRL: WRAP_TOP (16-12), WRAP_BOTTOM (11-7)
#define EXECCTRL_WRAP(top, bottom) (((unsigned int)(top) << 12) | ((unsigned int)(bottom) << 7))
// SHIFTCTRL: autopush (16) at 32 bits (PUSH_THRESH 0, 24-20), IN shifting right (18), OUT right (19), as at reset
#define SHIFTCTRL_COUNTER ((1u << 19) | (1u << 18) | (1u << 16))
#define SHIFTCTRL_GATE ((1u << 19) | (1u << 18))
// PINCTRL: SET_COUNT (28-26), IN_BASE (19-15), SET_BASE (9-5)
#define PINCTRL_COUNTER(pin) ((unsigned int)(pin) << 15)
#define PINCTRL_GATE(pin, output) ((1u << 26) | ((unsigned int)(pin) << 15) | ((unsigned int)(output) << 5))

// The instructions (datasheet 11.4; pico-sdk's pio_instructions.h)
#define WAIT_PIN_0 0x2020u    // wait 0 pin 0
#define WAIT_PIN_1 0x20a0u    // wait 1 pin 0
#define JMP_X_DEC(address) (0x0040u | (unsigned int)(address))
#define JMP_Y_DEC(address) (0x0080u | (unsigned int)(address))
#define JMP(address) (0x0000u | (unsigned int)(address))
#define IN_X_32 0x4020u       // in x, 32
#define SET_X_0 0xe020u       // set x, 0
#define SET_PINS_0 0xe000u
#define SET_PINS_1 0xe001u
#define SET_PINDIRS_1 0xe081u
#define PULL_BLOCK 0x80a0u
#define PUSH_BLOCK 0x8020u
#define MOV_Y_OSR 0xa047u

// Where the programs sit in PIO2's instruction memory, all its own
#define COUNTER_AT 0u
#define GATE_AT (COUNTER_AT + 3u)

#define MACHINES 4

static unsigned int loaded;               // the programs are in PIO2's instruction memory
static signed char machine_pin[MACHINES]; // the pin a state machine counts, or -1; 0 until loaded

static unsigned int interrupts_off(void)
{
    return armv7m_mask();
}

static void interrupts_back(unsigned int before)
{
    armv7m_unmask(before);
}

static void check_pin(int pin)
{
    if (pin < 0 || pin >= PIN_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: GPIO {0} cannot be a pulse counter's input: the "
            "RP2350A's are GPIO 0 to 29. (Parameter 'pin')", pin, 0, 0, 0);
    }
}

// The state machine that counts pin; -1 for none.
static int find(int pin)
{
    for (int sm = 0; loaded && sm < MACHINES; sm++)
    {
        if (machine_pin[sm] == pin)
        {
            return sm;
        }
    }

    return -1;
}

static unsigned int machine_of(int pin)
{
    check_pin(pin);
    int sm = find(pin);
    if (sm < 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} does not count: call "
            "PulseCounter.Open({0}) first.", pin, 0, 0, 0);
    }

    return (unsigned int)sm;
}

// A state machine no pin counts with: from 3 down; -1 for none.
static int free_machine(void)
{
    for (int sm = MACHINES - 1; sm >= 0; sm--)
    {
        if (machine_pin[sm] < 0)
        {
            return sm;
        }
    }

    return -1;
}

// PIO2 through a reset and out of it, and the two programs into its instruction memory.
static void load(void)
{
    rp2350_reset(RESET_PIO2);

    static const unsigned short programs[] =
    {
        WAIT_PIN_0, WAIT_PIN_1, JMP_X_DEC(COUNTER_AT),
        PULL_BLOCK, MOV_Y_OSR, WAIT_PIN_1, WAIT_PIN_0, SET_PINS_1, WAIT_PIN_1, WAIT_PIN_0, JMP_Y_DEC(GATE_AT + 5u),
        SET_PINS_0, PUSH_BLOCK,
    };
    for (unsigned int i = 0; i < sizeof programs / sizeof programs[0]; i++)
    {
        REG(PIO2_INSTR_MEM0 + 4u * (COUNTER_AT + i)) = programs[i];
    }

    for (int sm = 0; sm < MACHINES; sm++)
    {
        machine_pin[sm] = -1;
    }

    loaded = 1;
}

// The state machine's RX FIFO emptied: SHIFTCTRL's FJOIN_RX set for a moment, which empties both FIFOs (datasheet
// 11.7, SM0_SHIFTCTRL), and what is still in it read (a simulator that does not empty them so).
static void empty_fifos(unsigned int sm, unsigned int shiftctrl)
{
    REG(SM(sm, PIO2_SM0_SHIFTCTRL)) = shiftctrl | (1u << 31);
    REG(SM(sm, PIO2_SM0_SHIFTCTRL)) = shiftctrl;
    while ((REG(PIO2_FSTAT) & FSTAT_RXEMPTY(sm)) == 0)
    {
        (void)REG(PIO2_RXF0 + 4u * sm);
    }
}

// A state machine stopped, its FIFOs empty and its flags clear, then set up for a program from `at` to `top` on the
// pins of pinctrl, restarted, and run from `at` (enabled by the caller).
static void set_up(unsigned int sm, unsigned int at, unsigned int top, unsigned int shiftctrl, unsigned int pinctrl)
{
    REG(PIO2_CTRL + ALIAS_CLEAR) = CTRL_SM_ENABLE(sm);
    REG(SM(sm, PIO2_SM0_CLKDIV)) = 1u << 16;
    REG(SM(sm, PIO2_SM0_EXECCTRL)) = EXECCTRL_WRAP(top, at);
    empty_fifos(sm, shiftctrl);
    REG(SM(sm, PIO2_SM0_PINCTRL)) = pinctrl;
    REG(PIO2_FDEBUG) = FDEBUG_ALL(sm);
    REG(PIO2_CTRL + ALIAS_SET) = CTRL_SM_RESTART(sm) | CTRL_CLKDIV_RESTART(sm);
    REG(SM(sm, PIO2_SM0_INSTR)) = JMP(at);
}

// The count of state machine sm: X, by a forced IN X, 32 (autopush puts it into the RX FIFO), as 0 - X.
static unsigned int count_of(unsigned int sm)
{
    unsigned int masked = interrupts_off();
    while ((REG(PIO2_FSTAT) & FSTAT_RXEMPTY(sm)) == 0)
    {
        (void)REG(PIO2_RXF0 + 4u * sm);
    }

    REG(SM(sm, PIO2_SM0_INSTR)) = IN_X_32;
    while ((REG(PIO2_FSTAT) & FSTAT_RXEMPTY(sm)) != 0)
    {
    }

    unsigned int x = REG(PIO2_RXF0 + 4u * sm);
    interrupts_back(masked);
    return 0u - x;
}

void ChipSharp_Runtime_PulseCounterOpen(int pin)
{
    check_pin(pin);
    unsigned int masked = interrupts_off();
    if (!loaded)
    {
        load();
    }

    int sm = find(pin);
    if (sm < 0)
    {
        sm = free_machine();
    }

    if (sm < 0)
    {
        interrupts_back(masked);
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} cannot count: the RP2350's counters are "
            "PIO2's 4 state machines, and 4 other pins count already (PulseCounter.Close one first).", pin, 0, 0, 0);
    }

    // the pin an input of SIO (nothing drives it), its pad's input on, its isolation off and its pulls as they were
    REG(SIO_GPIO_OE_CLR) = 1u << pin;
    rp2350_select_function(pin, FUNCTION_SIO);

    set_up((unsigned int)sm, COUNTER_AT, COUNTER_AT + 2u, SHIFTCTRL_COUNTER, PINCTRL_COUNTER(pin));
    REG(SM(sm, PIO2_SM0_INSTR)) = SET_X_0;
    machine_pin[sm] = (signed char)pin;
    REG(PIO2_CTRL + ALIAS_SET) = CTRL_SM_ENABLE(sm);
    interrupts_back(masked);
}

unsigned int ChipSharp_Runtime_PulseCounterRead(int pin)
{
    return count_of(machine_of(pin));
}

void ChipSharp_Runtime_PulseCounterClear(int pin)
{
    unsigned int sm = machine_of(pin);
    REG(SM(sm, PIO2_SM0_INSTR)) = SET_X_0;
}

// TIMER0's next tick from now (it counts microseconds), and the count read right after it, interrupts masked.
static unsigned int tick_and_count(unsigned int sm, unsigned int *count)
{
    unsigned int masked = interrupts_off();
    unsigned int now = REG(TIMER0_TIMERAWL);
    unsigned int tick;
    while ((tick = REG(TIMER0_TIMERAWL)) == now)
    {
    }

    *count = count_of(sm);
    interrupts_back(masked);
    return tick;
}

int ChipSharp_Runtime_PulseCounterMeasure(int pin, int microseconds)
{
    unsigned int sm = machine_of(pin);
    if (microseconds <= 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: PulseCounter.Measure's time is {0} us: it must be "
            "above 0. (Parameter 'microseconds')", microseconds, 0, 0, 0);
    }

    unsigned int first;
    unsigned int start = tick_and_count(sm, &first);
    unsigned int end = start + (unsigned int)microseconds;
    // asleep until 20 us before the end, then the timer watched: the count read as it reaches the end
    unsigned int left = end - REG(TIMER0_TIMERAWL);
    if ((int)left > 20)
    {
        ChipSharp_Runtime_DelayMicroseconds((int)left - 20);
    }

    unsigned int masked = interrupts_off();
    while ((int)(REG(TIMER0_TIMERAWL) - end) < 0)
    {
    }

    unsigned int last = count_of(sm);
    interrupts_back(masked);
    return (int)(last - first);
}

int ChipSharp_Runtime_PulseCounterGate(int pin, int output, int periods, int timeout)
{
    unsigned int counter = machine_of(pin);
    if (output < 0 || output >= PIN_COUNT || output == pin)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: GPIO {0} cannot be the gate's output: it must be "
            "one of GPIO 0 to 29, not the counted pin. (Parameter 'output')", output, 0, 0, 0);
    }

    if (periods <= 0 || timeout <= 0)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: PulseCounter.Gate's periods ({0}) and timeout "
            "({1} us) must be above 0.", periods, timeout, 0, 0);
    }

    int sm = free_machine();
    if (sm < 0)
    {
        chipsharp_hardware_failure("System.InvalidOperationException: PulseCounter.Gate needs a state machine of its own "
            "while it runs, and PIO2's 4 count pins already (PulseCounter.Close one first).", 0, 0, 0, 0);
    }

    // the gate's state machine on the pins, the output its own, low; periods - 1 waiting in its TX FIFO
    set_up((unsigned int)sm, GATE_AT, GATE_AT + 9u, SHIFTCTRL_GATE, PINCTRL_GATE(pin, output));
    REG(SM(sm, PIO2_SM0_INSTR)) = SET_PINS_0;
    REG(SM(sm, PIO2_SM0_INSTR)) = SET_PINDIRS_1;
    rp2350_select_function(output, FUNCTION_PIO2);
    REG(PIO2_TXF0 + 4u * (unsigned int)sm) = (unsigned int)periods - 1u;
    REG(PIO2_CTRL + ALIAS_SET) = CTRL_SM_ENABLE(sm);

    // done when it pushes; given up when the count stands still for the timeout
    unsigned int seen = count_of(counter);
    unsigned int since = REG(TIMER0_TIMERAWL);
    int done = 1;
    while ((REG(PIO2_FSTAT) & FSTAT_RXEMPTY(sm)) != 0)
    {
        unsigned int count = count_of(counter);
        unsigned int now = REG(TIMER0_TIMERAWL);
        if (count != seen)
        {
            seen = count;
            since = now;
        }
        else if (now - since > (unsigned int)timeout)
        {
            done = 0;
            break;
        }
    }

    // the state machine stopped and the output low, then SIO's: a plain output, low
    REG(PIO2_CTRL + ALIAS_CLEAR) = CTRL_SM_ENABLE(sm);
    REG(SM(sm, PIO2_SM0_INSTR)) = SET_PINS_0;
    REG(SIO_GPIO_OUT_CLR) = 1u << output;
    REG(SIO_GPIO_OE_SET) = 1u << output;
    rp2350_select_function(output, FUNCTION_SIO);
    empty_fifos((unsigned int)sm, SHIFTCTRL_GATE);
    return done;
}

void ChipSharp_Runtime_PulseCounterClose(int pin)
{
    int sm = pin >= 0 && pin < PIN_COUNT ? find(pin) : -1;
    if (sm >= 0)
    {
        REG(PIO2_CTRL + ALIAS_CLEAR) = CTRL_SM_ENABLE(sm);
        machine_pin[sm] = -1;
    }
}
