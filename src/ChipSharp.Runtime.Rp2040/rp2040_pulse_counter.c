// ChipSharp runtime for the Raspberry Pi RP2040: pulse counters (ChipSharp.Hardware.PulseCounter), on PIO1.
//
// Freestanding, like rp2040_runtime.c. A counter is a PIO state machine that waits for each rising edge of its pin and
// counts it in its X register (datasheet 3.4.3 WAIT, 3.4.2 JMP X--), 32 bits, with no interrupt and no limit:
//
//   c+0  wait 0 pin 0      the pin low (PINCTRL's IN_BASE is the pin)
//   c+1  wait 1 pin 0      then high: a rising edge
//   c+2  jmp x--, c+0      X less 1 (the jump, or the wrap from c+2 to c+0 when X was 0, goes back)
//
// X starts at 0, so the count is 0 - X. The program reads it without stopping the state machine: it writes IN X, 32 to
// the state machine's INSTR register, which runs it at once, "momentarily interrupting other execution" (datasheet
// 3.2.2; a WAIT stalls by doing itself again each cycle, so the forced instruction takes one cycle and the WAIT goes
// on), and with autopush at 32 bits the IN puts X into the RX FIFO, which the program reads. A forced SET X, 0 clears
// the count. A counter's edge takes three cycles of clk_sys (125 MHz): each half of the signal must last two cycles, and
// the pads' input synchronisers add two cycles' delay to both edges alike: 31 MHz in theory, the rate the datasheet's
// "a few MHz" uses are far below.
//
// Gate is a second program, on a state machine no pin counts with, for the time it runs, so the output changes on the
// PIO's own clock, a few cycles after each falling edge (8 ns a cycle) whatever the program does meanwhile:
//
//   g+0  pull block        periods - 1, from the TX FIFO
//   g+1  mov y, osr
//   g+2  wait 1 pin 0      the pin high, then
//   g+3  wait 0 pin 0      low: a falling edge
//   g+4  set pins, 1       the output high (SET_BASE is the output)
//   g+5  wait 1 pin 0
//   g+6  wait 0 pin 0      each falling edge after it
//   g+7  jmp y--, g+5      periods of them
//   g+8  set pins, 0       the output low
//   g+9  push block        done (the wrap goes back to g+0)
//
// The program waits for the push; meanwhile it watches the count of the counted pin (a forced IN, as Read does) and
// the timer (TIMERAWL), and when the count has not moved for the timeout it stops the state machine and forces the
// output low (SET PINS, 0). Then the output is a plain output again (SIO's, low).
//
// Measure reads the count right after the timer (1 MHz, the crystal's) ticks over at each end of the window, with
// interrupts masked, so the window is exact to the read's few cycles; in between it sleeps (Timing's delays).
//
// The PIO. PIO1 only: Bitstream takes PIO0's state machines, then PIO1's from its 5th pin on, and puts PIO1 through a
// reset when it first uses it (rp2040_bitstream.c), so a program that counts may also have 4 bit streams (PIO0's), or
// more when they open before the counters do. PIO1 comes out of reset here only while it is in reset (not Bitstream's
// yet), the counters take the state machines from 3 down, skipping any that runs, and the programs sit at 16 on in its
// instruction memory (Bitstream's are at 0-15). So "pulseCounter": 4, and Gate needs one of them free while it runs.
//
//   ChipSharp_Runtime_PulseCounterOpen     a state machine counts the pin from 0 (the pin an input of SIO, its pulls kept)
//   ChipSharp_Runtime_PulseCounterRead     the count (0 - X), by a forced IN X, 32
//   ChipSharp_Runtime_PulseCounterClear    a forced SET X, 0
//   ChipSharp_Runtime_PulseCounterMeasure  the counts at the window's two ends, timed by TIMERAWL
//   ChipSharp_Runtime_PulseCounterGate     the gate's program on a free state machine
//   ChipSharp_Runtime_PulseCounterClose    the state machine stopped and free
//
// A pin the chip does not have, a fifth pin, a use before Open, and a time or count at or below 0 stop the program
// with a message (chipsharp_hardware_failure, rp2040_failures.c).

#include "chipsharp_hardware.h"

#define REG(address) (*(volatile unsigned int *)(address))

#define ALIAS_SET 0x2000u
#define ALIAS_CLEAR 0x3000u

#define RESETS_RESET 0x4000c000u
#define RESETS_RESET_DONE 0x4000c008u
#define RESET_PIO1 (1u << 11) // datasheet 2.14.3, RESET: PIO0 bit 10, PIO1 bit 11

#define IO_BANK0_GPIO_CTRL(pin) (0x40014004u + 8u * (unsigned int)(pin))
#define PADS_BANK0_GPIO(pin) (0x4001c004u + 4u * (unsigned int)(pin))
#define PAD_INPUT_ENABLE (1u << 6)
#define PAD_OUTPUT_DISABLE (1u << 7)
#define FUNCTION_PIO1 7u // GPIOn_CTRL's FUNCSEL (datasheet 2.19.2)
#define FUNCTION_SIO 5u
#define PIN_COUNT 30

#define SIO_GPIO_OUT_CLR 0xd0000018u
#define SIO_GPIO_OE_SET 0xd0000024u
#define SIO_GPIO_OE_CLR 0xd0000028u

// the timer's count of microseconds, its low 32 bits
#define TIMER_TIMERAWL 0x40054028u

// PIO1's registers (datasheet 3.7), each state machine's 0x18 after the one before
#define PIO1_CTRL 0x50300000u
#define PIO1_FSTAT 0x50300004u
#define PIO1_FDEBUG 0x50300008u
#define PIO1_TXF0 0x50300010u
#define PIO1_RXF0 0x50300020u
#define PIO1_INSTR_MEM0 0x50300048u
#define PIO1_SM0_CLKDIV 0x503000c8u
#define PIO1_SM0_EXECCTRL 0x503000ccu
#define PIO1_SM0_SHIFTCTRL 0x503000d0u
#define PIO1_SM0_INSTR 0x503000d8u
#define PIO1_SM0_PINCTRL 0x503000dcu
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

// The instructions (datasheet 3.4; pico-sdk's pio_instructions.h)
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

// Where the programs sit in PIO1's instruction memory: above Bitstream's 0-15
#define COUNTER_AT 16u
#define GATE_AT (COUNTER_AT + 3u)

#define MACHINES 4

__attribute__((noreturn)) void chipsharp_hardware_failure(const char *text, int n0, int n1, int n2, int n3);

static unsigned int loaded;               // the programs are in PIO1's instruction memory
static signed char machine_pin[MACHINES]; // the pin a state machine counts, or -1; 0 until loaded

static unsigned int interrupts_off(void)
{
    unsigned int primask;
    __asm__ volatile("mrs %0, primask\n\tcpsid i" : "=r"(primask)::"memory");
    return primask;
}

static void interrupts_back(unsigned int primask)
{
    __asm__ volatile("msr primask, %0" ::"r"(primask) : "memory");
}

static void check_pin(int pin)
{
    if (pin < 0 || pin >= PIN_COUNT)
    {
        chipsharp_hardware_failure("System.ArgumentOutOfRangeException: GPIO {0} cannot be a pulse counter's input: the "
            "RP2040's are GPIO 0 to 29. (Parameter 'pin')", pin, 0, 0, 0);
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

// A state machine no pin counts with and that does not run (Bitstream's 5th to 8th pins run on PIO1's, from 0 up):
// from 3 down; -1 for none.
static int free_machine(void)
{
    for (int sm = MACHINES - 1; sm >= 0; sm--)
    {
        if (machine_pin[sm] < 0 && (REG(PIO1_CTRL) & CTRL_SM_ENABLE(sm)) == 0)
        {
            return sm;
        }
    }

    return -1;
}

// PIO1 out of reset unless it is already (Bitstream's), and the two programs into its instruction memory.
static void load(void)
{
    if ((REG(RESETS_RESET) & RESET_PIO1) != 0)
    {
        REG(RESETS_RESET + ALIAS_CLEAR) = RESET_PIO1;
        while ((REG(RESETS_RESET_DONE) & RESET_PIO1) == 0)
        {
        }
    }

    static const unsigned short programs[] =
    {
        WAIT_PIN_0, WAIT_PIN_1, JMP_X_DEC(COUNTER_AT),
        PULL_BLOCK, MOV_Y_OSR, WAIT_PIN_1, WAIT_PIN_0, SET_PINS_1, WAIT_PIN_1, WAIT_PIN_0, JMP_Y_DEC(GATE_AT + 5u),
        SET_PINS_0, PUSH_BLOCK,
    };
    for (unsigned int i = 0; i < sizeof programs / sizeof programs[0]; i++)
    {
        REG(PIO1_INSTR_MEM0 + 4u * (COUNTER_AT + i)) = programs[i];
    }

    for (int sm = 0; sm < MACHINES; sm++)
    {
        machine_pin[sm] = -1;
    }

    loaded = 1;
}

// The state machine's RX FIFO emptied: SHIFTCTRL's FJOIN_RX set for a moment, which empties both FIFOs (datasheet
// 3.7, SM0_SHIFTCTRL), and what is still in it read (rp2040js does not empty them so).
static void empty_fifos(unsigned int sm, unsigned int shiftctrl)
{
    REG(SM(sm, PIO1_SM0_SHIFTCTRL)) = shiftctrl | (1u << 31);
    REG(SM(sm, PIO1_SM0_SHIFTCTRL)) = shiftctrl;
    while ((REG(PIO1_FSTAT) & FSTAT_RXEMPTY(sm)) == 0)
    {
        (void)REG(PIO1_RXF0 + 4u * sm);
    }
}

// A state machine stopped, its FIFOs empty and its flags clear, then set up for a program from `at` to `top` on the
// pins of pinctrl, restarted, and run from `at` (enabled by the caller).
static void set_up(unsigned int sm, unsigned int at, unsigned int top, unsigned int shiftctrl, unsigned int pinctrl)
{
    REG(PIO1_CTRL + ALIAS_CLEAR) = CTRL_SM_ENABLE(sm);
    REG(SM(sm, PIO1_SM0_CLKDIV)) = 1u << 16;
    REG(SM(sm, PIO1_SM0_EXECCTRL)) = EXECCTRL_WRAP(top, at);
    empty_fifos(sm, shiftctrl);
    REG(SM(sm, PIO1_SM0_PINCTRL)) = pinctrl;
    REG(PIO1_FDEBUG) = FDEBUG_ALL(sm);
    REG(PIO1_CTRL + ALIAS_SET) = CTRL_SM_RESTART(sm) | CTRL_CLKDIV_RESTART(sm);
    REG(SM(sm, PIO1_SM0_INSTR)) = JMP(at);
}

// The count of state machine sm: X, by a forced IN X, 32 (autopush puts it into the RX FIFO), as 0 - X.
static unsigned int count_of(unsigned int sm)
{
    unsigned int primask = interrupts_off();
    while ((REG(PIO1_FSTAT) & FSTAT_RXEMPTY(sm)) == 0)
    {
        (void)REG(PIO1_RXF0 + 4u * sm);
    }

    REG(SM(sm, PIO1_SM0_INSTR)) = IN_X_32;
    while ((REG(PIO1_FSTAT) & FSTAT_RXEMPTY(sm)) != 0)
    {
    }

    unsigned int x = REG(PIO1_RXF0 + 4u * sm);
    interrupts_back(primask);
    return 0u - x;
}

void ChipSharp_Runtime_PulseCounterOpen(int pin)
{
    check_pin(pin);
    unsigned int primask = interrupts_off();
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
        interrupts_back(primask);
        chipsharp_hardware_failure("System.InvalidOperationException: GPIO {0} cannot count: the RP2040's counters are "
            "PIO1's 4 state machines, and none is free (PulseCounter.Close a pin first; Bitstream's 5th to 8th pins take "
            "them too).", pin, 0, 0, 0);
    }

    // the pin an input of SIO (nothing drives it), its pad's input on and its pulls as they were
    REG(SIO_GPIO_OE_CLR) = 1u << pin;
    REG(IO_BANK0_GPIO_CTRL(pin)) = FUNCTION_SIO;
    REG(PADS_BANK0_GPIO(pin)) |= PAD_INPUT_ENABLE;

    set_up((unsigned int)sm, COUNTER_AT, COUNTER_AT + 2u, SHIFTCTRL_COUNTER, PINCTRL_COUNTER(pin));
    REG(SM(sm, PIO1_SM0_INSTR)) = SET_X_0;
    machine_pin[sm] = (signed char)pin;
    REG(PIO1_CTRL + ALIAS_SET) = CTRL_SM_ENABLE(sm);
    interrupts_back(primask);
}

unsigned int ChipSharp_Runtime_PulseCounterRead(int pin)
{
    return count_of(machine_of(pin));
}

void ChipSharp_Runtime_PulseCounterClear(int pin)
{
    unsigned int sm = machine_of(pin);
    REG(SM(sm, PIO1_SM0_INSTR)) = SET_X_0;
}

void ChipSharp_Runtime_DelayMicroseconds(int microseconds);

// The timer's next tick from now (it counts microseconds), and the count read right after it, interrupts masked.
static unsigned int tick_and_count(unsigned int sm, unsigned int *count)
{
    unsigned int primask = interrupts_off();
    unsigned int now = REG(TIMER_TIMERAWL);
    unsigned int tick;
    while ((tick = REG(TIMER_TIMERAWL)) == now)
    {
    }

    *count = count_of(sm);
    interrupts_back(primask);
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
    unsigned int left = end - REG(TIMER_TIMERAWL);
    if ((int)left > 20)
    {
        ChipSharp_Runtime_DelayMicroseconds((int)left - 20);
    }

    unsigned int primask = interrupts_off();
    while ((int)(REG(TIMER_TIMERAWL) - end) < 0)
    {
    }

    unsigned int last = count_of(sm);
    interrupts_back(primask);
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
            "while it runs, and PIO1's 4 count pins already (PulseCounter.Close one first).", 0, 0, 0, 0);
    }

    // the gate's state machine on the pins, the output its own, low; periods - 1 waiting in its TX FIFO
    set_up((unsigned int)sm, GATE_AT, GATE_AT + 9u, SHIFTCTRL_GATE, PINCTRL_GATE(pin, output));
    REG(SM(sm, PIO1_SM0_INSTR)) = SET_PINS_0;
    REG(SM(sm, PIO1_SM0_INSTR)) = SET_PINDIRS_1;
    unsigned int pad = REG(PADS_BANK0_GPIO(output));
    REG(PADS_BANK0_GPIO(output)) = (pad & ~PAD_OUTPUT_DISABLE) | PAD_INPUT_ENABLE;
    REG(IO_BANK0_GPIO_CTRL(output)) = FUNCTION_PIO1;
    REG(PIO1_TXF0 + 4u * (unsigned int)sm) = (unsigned int)periods - 1u;
    REG(PIO1_CTRL + ALIAS_SET) = CTRL_SM_ENABLE(sm);

    // done when it pushes; given up when the count stands still for the timeout
    unsigned int seen = count_of(counter);
    unsigned int since = REG(TIMER_TIMERAWL);
    int done = 1;
    while ((REG(PIO1_FSTAT) & FSTAT_RXEMPTY(sm)) != 0)
    {
        unsigned int count = count_of(counter);
        unsigned int now = REG(TIMER_TIMERAWL);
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
    REG(PIO1_CTRL + ALIAS_CLEAR) = CTRL_SM_ENABLE(sm);
    REG(SM(sm, PIO1_SM0_INSTR)) = SET_PINS_0;
    REG(SIO_GPIO_OUT_CLR) = 1u << output;
    REG(SIO_GPIO_OE_SET) = 1u << output;
    REG(IO_BANK0_GPIO_CTRL(output)) = FUNCTION_SIO;
    empty_fifos((unsigned int)sm, SHIFTCTRL_GATE);
    return done;
}

void ChipSharp_Runtime_PulseCounterClose(int pin)
{
    int sm = pin >= 0 && pin < PIN_COUNT ? find(pin) : -1;
    if (sm >= 0)
    {
        REG(PIO1_CTRL + ALIAS_CLEAR) = CTRL_SM_ENABLE(sm);
        machine_pin[sm] = -1;
    }
}
