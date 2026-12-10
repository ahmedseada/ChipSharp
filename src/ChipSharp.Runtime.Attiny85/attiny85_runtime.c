// ChipSharp runtime for the Microchip ATtiny85 (the chip on its own at 8 MHz, the Digispark at 16.5 MHz): what this chip
// needs on top of the AVR runtime (src/ChipSharp.Runtime.Avr: start-up, the vector table, the math helpers, the stops;
// on this chip's avr25 core: RJMP and RCALL, no MUL). Not yet tried on a real chip.
//
// Freestanding: no C library, no avr-libc, and no header but ChipSharp's hardware contract (chipsharp_hardware.h), which
// this file and the others of the attiny85 runtime implement, and the board's (attiny85_board.h, which the runtime
// writes: the clock and what is timed from it, the console's pin and speed). Register addresses and bits are from the
// ATtiny25/45/85 datasheet (Atmel-2586Q, 08/2013; its register summary, chapter 22), as data addresses (what LD and ST
// reach: the I/O registers at 0x20-0x5f). A C# int is 32 bits, a long in AVR's C, whose int has 16.
//
//   chipsharp_chip_init                start-up (chipsharp_start, avr_runtime.c, calls it before the program, with
//                                      interrupts still off): the clock prescaler at 1, the watchdog off, Timer0
//                                      counting the clock. OSCCAL is left as it is: the Digispark's micronucleus tunes
//                                      it to 16.5 MHz and leaves it for the program
//   ChipSharp_Runtime_Pin...           ChipSharp.Hardware.Pin by the pin's bit of port B: 0-4 are PB0-PB4; other numbers
//                                      (PB5, the reset, among them) are ignored and read as low. Input is high
//                                      impedance, with no pull-up; Input(pin, Pull.Up) sets its bit of PORTB (the chip
//                                      has no pull-down)
//   ChipSharp_Runtime_PinLow, Release  Pin.Low and Pin.Release, for an open-drain line (1-Wire, DHT), and Pin.PulseIn
//   ChipSharp_Runtime_PinPulseIn
//   ChipSharp_Runtime_Interrupts...    ChipSharp.Hardware.Interrupts: SREG's I bit (cli), and back as it was
//   ChipSharp_Runtime_Delay...         ChipSharp.Hardware.Timing: below a millisecond a loop of the instructions'
//                                      cycles; longer, waits watching the clock (Timer0), a few microseconds more
//   ChipSharp_Runtime_Clock...         the clock (DateTime.Now, Clock.Start) and the uptime (Stopwatch,
//                                      Environment.TickCount), microseconds from Timer0's rounds and count
//   ChipSharp_Runtime_Register...      ChipSharp.Hardware.Registers: one byte at that data address (the value's low 8 bits)
//   chipsharp_console_write            where Console.Write and Console.WriteLine write (their text comes from
//                                      chipsharp_console.c): the console, 8N1 sent bit by bit on the board's pin
//                                      (ATTINY85_CONSOLE_PIN), set up on the first write
//   chipsharp_failure_write            where the AVR runtime's failure messages go (avr_failures.c, .NET's "Unhandled
//                                      exception. ..."), and the peripherals' (attiny85_failures.c): the same console
//   chipsharp_interrupt                where the runtime's interrupts come (attiny85_interrupts.S), to the handler the
//                                      runtime file that uses each interrupt put in chipsharp_interrupt_hooks
//
// The clock: Timer0 counts the clock / 64 (8 us a count at 8 MHz, 3.88 us at 16.5 MHz; / 256 under a console slower than
// 19200 baud), from 0 to 255 and round again (normal mode), and its overflow interrupt (TIM0_OVF, __vector_5: DS Table
// 9-1, vector 6) adds a round's microseconds (2048 at 8 MHz, 992 32/33 at 16.5 MHz: the parts carried) to a 64-bit count
// of them. Reading the clock with interrupts off takes in an overflow that has come and not been counted, and clears
// its flag: the clock goes on with interrupts off for as long as something reads it once a round. Timer0's compare A is
// the timer event's (attiny85_events.c); Timer1 is the PWM outputs' (attiny85_pwm.c). Timer0's own outputs (OC0A on
// PB0, OC0B on PB1) make no PWM: Timer0's period is the clock's.
//
// The console: no UART on this chip, so each bit is put on the pin by the instructions, timed by their cycles (a loop of
// ATTINY85_CONSOLE_DELAY turns of 4, and EXTRA): start bit, 8 bits from bit 0, stop bit, with interrupts off for the
// byte (87 us at 115200 baud), which shifts an interrupt that comes then by as much at most. Timer0's round is longer
// than two bytes, so its overflow waits and is not lost. The pin drives high (idle) from the first write on, and is
// the console's from then on.

#include "chipsharp_hardware.h"
#include "attiny85_board.h"

typedef unsigned char u8;
typedef unsigned int u16;
typedef long i32;
typedef unsigned long u32;
typedef long long i64;
typedef unsigned long long u64;

#define REG(address) (*(volatile u8 *)(u16)(address))

#define SREG 0x5f
#define MCUSR 0x54
#define MCUSR_WDRF 0x08u
#define WDTCR 0x41
#define WDTCR_WDCE 0x10u
#define WDTCR_WDE 0x08u
#define CLKPR 0x46
#define CLKPR_CLKPCE 0x80u
#define PRR 0x40
#define PRR_TIMER0 0x04u

#define TIFR 0x58
#define TIFR_TOV0 0x02u
#define TIMSK 0x59
#define TIMSK_TOIE0 0x02u
#define TCCR0A 0x4a
#define TCCR0B 0x53
#define TCNT0 0x52

// Port B's registers: PINB (reads the pins; a 1 written toggles the output), DDRB (1: an output), PORTB (the level
// driven, or the pull-up of an input); PORTB as an I/O address too, for IN and OUT
#define PINB 0x36
#define DDRB 0x37
#define PORTB 0x38
#define PORTB_IO 0x18
#define PIN_COUNT 5

#define CONSOLE_MASK (1u << ATTINY85_CONSOLE_PIN)

typedef const __flash char flash_char;

#define TEXT_OF(name) #name
#define SECTION_NAME(number) ".progmem.data.chipsharp_runtime" TEXT_OF(number)
#define FLASH(text)                                                                                                    \
    (__extension__({                                                                                                   \
        static const __flash char flash_text[] __attribute__((section(SECTION_NAME(__COUNTER__)))) = text;             \
        flash_text;                                                                                                    \
    }))

// In attiny85_failures.c.
__attribute__((noreturn)) void chipsharp_hardware_failure(flash_char *text, i32 n0, i32 n1, i32 n2, i32 n3);

// Turns interrupts off and returns how they were (SREG), for interrupts_back: around what no handler may see half done.
static u8 interrupts_off(void)
{
    u8 sreg = REG(SREG);
    __asm__ volatile("cli" ::: "memory");
    return sreg;
}

static void interrupts_back(u8 sreg)
{
    __asm__ volatile("" ::: "memory");
    REG(SREG) = sreg;
}

// ---- Start-up and the clock --------------------------------------------------------------------------------------

// Microseconds since start-up at the end of the last round of Timer0 counted, and the parts of one (of
// ATTINY85_COUNT_DIVIDER) carried; and the rounds, for the delays, which count in Timer0's counts.
static volatile u64 clock_us;
static volatile u8 clock_parts;
static volatile u32 rounds;

// A round of Timer0 has ended: its microseconds counted. Interrupts are off.
static void round_done(void)
{
    rounds++;
    u64 us = clock_us + ATTINY85_ROUND_US;
#if ATTINY85_ROUND_PARTS != 0
    u8 parts = clock_parts + ATTINY85_ROUND_PARTS;
    if (parts >= ATTINY85_COUNT_DIVIDER)
    {
        parts -= ATTINY85_COUNT_DIVIDER;
        us++;
    }

    clock_parts = parts;
#endif
    clock_us = us;
}

// TIM0_OVF: Timer0 went from 255 to 0.
__attribute__((signal)) void __vector_5(void)
{
    round_done();
}

void chipsharp_chip_init(void)
{
    // The clock undivided (CLKPR: CLKPCE, then the prescaler within 4 cycles; DS 6.5.2), should the chip have CKDIV8
    // programmed, as a new one has (1 MHz). The watchdog off: a watchdog reset leaves it on, at its shortest time, and
    // WDRF set keeps WDE on (DS 8.5.2: WDRF cleared first, then WDCE and WDE at once, then 0 within 4 cycles).
    __asm__ volatile(
        "out %[clkpr], %[enable]\n\t"
        "out %[clkpr], __zero_reg__\n\t"
        :
        : [clkpr] "I"(CLKPR - 0x20), [enable] "r"((u8)CLKPR_CLKPCE)
        : "memory");
    REG(MCUSR) &= (u8)~MCUSR_WDRF;
    __asm__ volatile(
        "out %[wdtcr], %[change]\n\t"
        "out %[wdtcr], __zero_reg__\n\t"
        :
        : [wdtcr] "I"(WDTCR - 0x20), [change] "r"((u8)(WDTCR_WDCE | WDTCR_WDE))
        : "memory");

    REG(PRR) &= (u8)~PRR_TIMER0;
    REG(TCCR0A) = 0; // normal mode: 0 to 255, then 0 again
    REG(TCNT0) = 0;
    REG(TIFR) = TIFR_TOV0; // write 1 to clear
    REG(TIMSK) |= TIMSK_TOIE0;
    REG(TCCR0B) = ATTINY85_TIMER0_CLOCK;
}

// Timer0's count now and the microseconds counted to its round, with interrupts off: an overflow that has come and
// whose interrupt has not run (interrupts are off, or this runs in a handler) is counted here, and its flag cleared, so
// that the handler does not count it again. The count is read again after it: it may have been read just before.
static u8 clock_read(u64 *us, u8 *parts)
{
    u8 sreg = interrupts_off();
    u8 count = REG(TCNT0);
    if ((REG(TIFR) & TIFR_TOV0) != 0)
    {
        round_done();
        REG(TIFR) = TIFR_TOV0;
        count = REG(TCNT0);
    }

    *us = clock_us;
    *parts = clock_parts;
    interrupts_back(sreg);
    return count;
}

// Microseconds since start-up, all 64 bits: the rounds' and the count's (2^COUNT_SHIFT / COUNT_DIVIDER each).
u64 chipsharp_clock_microseconds(void)
{
    u64 us;
    u8 parts;
    u8 count = clock_read(&us, &parts);
#if (255ul << ATTINY85_COUNT_SHIFT) + ATTINY85_COUNT_DIVIDER < 65536ul
    return us + (u16)(((u16)count << ATTINY85_COUNT_SHIFT) + parts) / ATTINY85_COUNT_DIVIDER;
#else
    return us + (((u32)count << ATTINY85_COUNT_SHIFT) + parts) / ATTINY85_COUNT_DIVIDER;
#endif
}

// Timer0's counts since start-up, their low 32 bits (rounds * 256 + the count), with a pending overflow taken in as
// clock_read does: what the delays watch, in a few instructions.
static u32 counts_now(void)
{
    u8 sreg = interrupts_off();
    u8 count = REG(TCNT0);
    if ((REG(TIFR) & TIFR_TOV0) != 0)
    {
        round_done();
        REG(TIFR) = TIFR_TOV0;
        count = REG(TCNT0);
    }

    u32 now = rounds << 8 | count;
    interrupts_back(sreg);
    return now;
}

// ---- Pins --------------------------------------------------------------------------------------------------------

// The mask of pin in port B: 0 for a number the program cannot use (PB5, the reset, and any other). From a table: a
// shift by a number the compiler does not know is a loop on AVR.
static u8 pin_mask(i32 pin)
{
    static const __flash u8 masks[PIN_COUNT] = {0x01, 0x02, 0x04, 0x08, 0x10};
    return (u32)pin < PIN_COUNT ? masks[(u8)pin] : 0u;
}

// The same for attiny85_events.c.
u8 chipsharp_pin_mask(i32 pin)
{
    return pin_mask(pin);
}

// Sets (high) or clears the bits of mask in a pin register, with interrupts off: a handler may change the same port.
static void change(u8 address, u8 mask, u8 high)
{
    u8 sreg = interrupts_off();
    REG(address) = high ? REG(address) | mask : REG(address) & (u8)~mask;
    interrupts_back(sreg);
}

// Pin.Output: DDRB's bit alone, so the pin drives what PORTB's bit holds, as on the Uno: an output keeps its level, a
// pin made one drives the level last written (low from start-up).
void ChipSharp_Runtime_PinOutput(i32 pin)
{
    u8 mask = pin_mask(pin);
    if (mask != 0)
    {
        change(DDRB, mask, 1);
    }
}

// Pin.Input: the pin stops driving, with no pull-up (PORTB low); Read reads it.
void ChipSharp_Runtime_PinInput(i32 pin)
{
    u8 mask = pin_mask(pin);
    if (mask != 0)
    {
        change(DDRB, mask, 0);
        change(PORTB, mask, 0);
    }
}

// Pin.Input(pin, pull): 0 none, 1 the pull-up (PORTB high on an input). The chip has no pull-down: any other pull leaves
// the pin with none (chipsharp check refuses a constant Pull.Down).
void ChipSharp_Runtime_PinInputPull(i32 pin, i32 pull)
{
    ChipSharp_Runtime_PinInput(pin);
    if (pull == 1)
    {
        u8 mask = pin_mask(pin);
        if (mask != 0)
        {
            change(PORTB, mask, 1);
        }
    }
}

// A bool arrives as an int; anything but 0 is high. PORTB's bit: an output's level at once, an input's for Output.
void ChipSharp_Runtime_PinWrite(i32 pin, i32 high)
{
    u8 mask = pin_mask(pin);
    if (mask != 0)
    {
        change(PORTB, mask, high != 0);
    }
}

// A 1 written to PINB toggles the bit of PORTB, in one write: nothing to keep from a handler.
void ChipSharp_Runtime_PinToggle(i32 pin)
{
    u8 mask = pin_mask(pin);
    if (mask != 0)
    {
        REG(PINB) = mask;
    }
}

// Returns a bool as 0 or 1: PINB's bit.
i32 ChipSharp_Runtime_PinRead(i32 pin)
{
    u8 mask = pin_mask(pin);
    return mask != 0 && (REG(PINB) & mask) != 0;
}

// ---- Open drain and pulses ---------------------------------------------------------------------------------------

// Pin.Low: PORTB's bit first (the pull-up off, or the latch low), then DDRB's: the pin drives low, never high on its way.
void ChipSharp_Runtime_PinLow(i32 pin)
{
    u8 mask = pin_mask(pin);
    if (mask == 0)
    {
        return;
    }

    u8 sreg = interrupts_off();
    REG(PORTB) &= (u8)~mask;
    REG(DDRB) |= mask;
    interrupts_back(sreg);
}

// Pin.Release: DDRB's bit first (the pin lets go: the line's resistor takes it high), then PORTB's (the pull-up on).
void ChipSharp_Runtime_PinRelease(i32 pin)
{
    u8 mask = pin_mask(pin);
    if (mask == 0)
    {
        return;
    }

    u8 sreg = interrupts_off();
    REG(DDRB) &= (u8)~mask;
    REG(PORTB) |= mask;
    interrupts_back(sreg);
}

// Pin.PulseIn: three waits on PINB's bit (the pin leaves the level, reaches it, leaves it again), each turn reading
// Timer0's count just before the pin, the counts added up in 32 bits (a turn takes far less than a round of Timer0),
// then made microseconds: a count's resolution (8 us at 8 MHz, 3.9 us at 16.5 MHz).
i32 ChipSharp_Runtime_PinPulseIn(i32 pin, i32 high, i32 timeout)
{
    u8 mask = pin_mask(pin);
    if (mask == 0 || timeout <= 0)
    {
        return 0;
    }

    u8 level = high != 0 ? mask : 0;
    // the timeout in counts, rounded up
    u32 limit = attiny85_times_divider((u32)timeout >> ATTINY85_COUNT_SHIFT) + ATTINY85_COUNT_DIVIDER;
    u32 waited = 0;
    u32 start = 0;
    u8 last = REG(TCNT0);
    for (u8 phase = 0; phase < 3; phase++)
    {
        u8 wanted = phase == 1 ? level : (u8)(level ^ mask);
        for (;;)
        {
            u8 now = REG(TCNT0);
            u8 seen = REG(PINB) & mask;
            waited += (u8)(now - last);
            last = now;
            if (seen == wanted)
            {
                break;
            }

            if (waited >= limit)
            {
                return 0;
            }
        }

        if (phase == 1)
        {
            start = waited;
        }
    }

    return (i32)(((u64)(waited - start) << ATTINY85_COUNT_SHIFT) / ATTINY85_COUNT_DIVIDER);
}

// ---- Interrupts off ----------------------------------------------------------------------------------------------

// Interrupts.Off: SREG as it was (its I bit, 0x80, says whether interrupts were on), with interrupts off; Restore puts it
// back.
i32 ChipSharp_Runtime_InterruptsOff(void)
{
    return interrupts_off();
}

void ChipSharp_Runtime_InterruptsRestore(i32 state)
{
    interrupts_back((u8)state);
}

// ---- Timing ------------------------------------------------------------------------------------------------------

// Waits microseconds (1 to 65535) by the instructions' cycles: a turn of ATTINY85_CYCLES_PER_US cycles (4 of the loop,
// the rest NOPs) for each, the clock's microsecond rounded up; an interrupt that comes meanwhile makes it longer.
static void spin(u16 microseconds)
{
    __asm__ volatile(
        "1:\n\t"
        ".rept %[nops]\n\t"
        "nop\n\t"
        ".endr\n\t"
        "sbiw %[count], 1\n\t"
        "brne 1b\n\t"
        : [count] "+w"(microseconds)
        : [nops] "n"(ATTINY85_CYCLES_PER_US - 4)
        : "memory");
}

// x * 1000, by shifts (the optimizer would make them a call of __mulsi3 again).
__attribute__((noinline)) u32 chipsharp_times_1000(u32 x)
{
    u32 a = x << 10;
    ATTINY85_OPAQUE(a);
    u32 b = x << 4;
    ATTINY85_OPAQUE(b);
    return a - b - (x << 3);
}

// x * 10, by shifts, in 64 bits (the same, __muldi3).
static u64 times_10(u64 x)
{
    u64 eight = x << 3;
    ATTINY85_OPAQUE(eight);
    return eight + (x << 1);
}

// Waits until counts of Timer0 have passed since from (a value of counts_now), and returns from + counts: the time
// it waited to, where the next wait starts.
static u32 wait_counts(u32 from, u32 counts)
{
    while ((u32)(counts_now() - from) < counts)
    {
    }

    return from + counts;
}

// Waits amount microseconds, or milliseconds, from Timer0's counts at from (read first thing, so that what the delay's
// own instructions take is in the time waited), in waits of 60 s at most: each the counts of its time rounded up, the
// first one more for the count that ran at from. So it waits at least the time given and at most a count more (8 us at
// 8 MHz, 3.9 us at 16.5 MHz), and a turn of the loop (some 6 us at 8 MHz). Out of line: a short delay saves no
// registers for it.
__attribute__((noinline)) static void delay(u32 from, u32 amount, u8 milliseconds)
{
    u32 more = 1;
    while (amount > 0)
    {
        u32 most = milliseconds ? 60000u : 60000000u;
        u32 step = amount > most ? most : amount;
        u32 microseconds = milliseconds ? chipsharp_times_1000(step) : step;
        from = wait_counts(from, ((attiny85_times_divider(microseconds) + (1ul << ATTINY85_COUNT_SHIFT) - 1u)
            >> ATTINY85_COUNT_SHIFT) + more);
        more = 0;
        amount -= step;
    }
}

void ChipSharp_Runtime_DelayMicroseconds(i32 microseconds)
{
    if (microseconds <= 0)
    {
        return;
    }

    if (microseconds < 1000)
    {
        spin((u16)microseconds);
        return;
    }

    delay(counts_now(), (u32)microseconds, 0);
}

void ChipSharp_Runtime_DelayMilliseconds(i32 milliseconds)
{
    u32 from = counts_now();
    if (milliseconds > 0)
    {
        delay(from, (u32)milliseconds, 1);
    }
}

// ---- The clock and the uptime ------------------------------------------------------------------------------------

// The software clock, in DateTime's ticks of 100 ns: the date it was given (Clock.Start), or 1 January 2000 until it is
// given one, and the clock's microseconds then.
static i64 clock_ticks = 630822816000000000LL;
static u64 clock_start;

i64 ChipSharp_Runtime_ClockUtcTicks(void)
{
    u8 sreg = interrupts_off();
    i64 ticks = clock_ticks;
    u64 since = chipsharp_clock_microseconds() - clock_start;
    interrupts_back(sreg);
    return ticks + (i64)times_10(since);
}

i64 ChipSharp_Runtime_ClockLocalTicks(void)
{
    return ChipSharp_Runtime_ClockUtcTicks();
}

void ChipSharp_Runtime_ClockStart(i64 ticks)
{
    u8 sreg = interrupts_off();
    clock_ticks = ticks;
    clock_start = chipsharp_clock_microseconds();
    interrupts_back(sreg);
}

i64 ChipSharp_Runtime_ClockTimestamp(void)
{
    return (i64)chipsharp_clock_microseconds();
}

i64 ChipSharp_Runtime_ClockFrequency(void)
{
    return 1000000;
}

i64 ChipSharp_Runtime_ClockElapsedTicks(i64 start, i64 end)
{
    return (i64)times_10((u64)(end - start));
}

i64 ChipSharp_Runtime_ClockTickCount64(void)
{
    return (i64)(chipsharp_clock_microseconds() / 1000u);
}

// ---- Registers ---------------------------------------------------------------------------------------------------

u32 ChipSharp_Runtime_RegisterRead(u32 address)
{
    return REG((u16)address);
}

void ChipSharp_Runtime_RegisterWrite(u32 address, u32 value)
{
    REG((u16)address) = (u8)value;
}

// ---- The console ---------------------------------------------------------------------------------------------------

static u8 console_started;

// Sends a byte, 8N1, on the console's pin: interrupts off, PORTB read once, then for each of the 10 bits (start, 8 from
// bit 0, stop) its level put in PORTB's copy and written, and a wait, each bit 9 + 4 * DELAY + EXTRA cycles from one OUT
// to the next exactly. Nothing else writes PORTB meanwhile (interrupts are off), so its other bits stay as they were.
static void console_byte(u8 value)
{
    u16 frame = (u16)value << 1 | 0x200u; // bit 0: the start bit (0); bits 1-8: the byte; bit 9: the stop bit (1)
    u8 bits = 10;
    u16 delay;
    u8 port;
    u8 sreg;
    __asm__ volatile(
        "in %[sreg], 0x3f\n\t"
        "cli\n\t"
        "in %[port], %[portb]\n"
        "1:\n\t"
        "bst %A[frame], 0\n\t"           // 1   the bit
        "bld %[port], %[pin]\n\t"        // 1
        "out %[portb], %[port]\n\t"      // 1   on the pin
        "ldi %A[delay], lo8(%[count])\n\t" // 1
        "ldi %B[delay], hi8(%[count])\n" // 1
        "2:\n\t"
        "sbiw %[delay], 1\n\t"           // 2   4 * DELAY - 1
        "brne 2b\n\t"                    // 2 (1)
        ".rept %[extra]\n\t"             // EXTRA
        "nop\n\t"
        ".endr\n\t"
        "lsr %B[frame]\n\t"              // 1   the next bit
        "ror %A[frame]\n\t"              // 1
        "dec %[bits]\n\t"                // 1
        "brne 1b\n\t"                    // 2
        "out 0x3f, %[sreg]\n\t"
        : [frame] "+r"(frame), [bits] "+r"(bits), [delay] "=&w"(delay), [port] "=&r"(port), [sreg] "=&r"(sreg)
        : [portb] "I"(PORTB_IO), [pin] "n"(ATTINY85_CONSOLE_PIN), [count] "n"(ATTINY85_CONSOLE_DELAY),
          [extra] "n"(ATTINY85_CONSOLE_EXTRA)
        : "memory");
}

// The console's pin drives high (the line idle) from the first write on, for a byte's time before the first start bit.
static void console_start(void)
{
    if (console_started)
    {
        return;
    }

    u8 sreg = interrupts_off();
    REG(PORTB) |= CONSOLE_MASK;
    REG(DDRB) |= CONSOLE_MASK;
    console_started = 1;
    interrupts_back(sreg);
    spin((u16)(10000000ul / ATTINY85_CONSOLE_BAUD + 1u));
}

// The peripherals' files (attiny85_adc.c, attiny85_pwm.c, attiny85_usi.c) ask before they take a pin: once the console
// has sent, its pin is the console's.
void chipsharp_console_pin_check(i32 pin)
{
    if (console_started && pin == ATTINY85_CONSOLE_PIN)
    {
        chipsharp_hardware_failure(FLASH("System.InvalidOperationException: Pin {0} is the console's: it sends "
            "Console.Write's text on " ATTINY85_BOARD " (its \"consoleTx\"), so it cannot be another peripheral's once the "
            "program has written to the console."), pin, 0, 0, 0);
    }
}

// A byte the program's code gives: in flash when its address has bit 15 set (0x8000 + its flash address, as the code
// generator gives its constants, see ChipSharp.Backend.Llvm's LlvmFlash), in RAM otherwise.
static u8 program_byte(const char *address)
{
    u16 bits = (u16)address;
    return (bits & 0x8000u) != 0 ? *(const __flash u8 *)(bits & 0x7fffu) : (u8)*address;
}

// Console.Write and Console.WriteLine (chipsharp_console.c) write here: text as UTF-8 bytes, in RAM or in flash.
void chipsharp_console_write(const char *bytes, unsigned int count)
{
    console_start();
    for (unsigned int i = 0; i < count; i++)
    {
        console_byte(program_byte(bytes + i));
    }
}

// The AVR runtime's failure messages (avr_failures.c), and the peripherals' (attiny85_failures.c), come here a piece at
// a time, in RAM; then chipsharp_halt_failure stops the program. Each byte has gone out when this returns: nothing is
// left for chipsharp_before_halt to send. Nowhere in a program that owns the console's port
// (ChipSharp.Hardware.ConsolePort, the end of this file: its build has chipsharp_console_port.h).
void chipsharp_failure_write(const char *text, unsigned int count)
{
#if __has_include("chipsharp_console_port.h")
    (void)text;
    (void)count;
#else
    console_start();
    for (unsigned int i = 0; i < count; i++)
    {
        console_byte((u8)text[i]);
    }
#endif
}

// ---- The runtime's interrupts ------------------------------------------------------------------------------------

// The handlers of the interrupts attiny85_interrupts.S takes, by kind: the pins' (INT0, PCINT0) and the timer event's
// (TIM0_COMPA). The file of each puts its handler here when the program first uses it (Pin.Watch, Timing.Every and
// After), so that a program that does not has none of them, nor their variables: the vector table in flash cannot
// change, and it names the entries in every program.
void (*volatile chipsharp_interrupt_hooks[2])(u8 source);

// attiny85_interrupts.S comes here, with registers and SREG saved, interrupts off: source is 0 for INT0, 1 PCINT0, 2
// TIM0_COMPA.
void chipsharp_interrupt(u8 source)
{
    void (*hook)(u8) = chipsharp_interrupt_hooks[source < 2 ? 0 : 1];
    if (hook != 0)
    {
        hook(source);
    }
}

// ---- The console's port as raw bytes (ChipSharp.Hardware.ConsolePort) -----------------------------------------------
//
// Only the build of a program that uses it has this part (the build has chipsharp_console_port.h,
// ChipSharp.Abstractions' ConsolePortRuntime): every other program is compiled without it, to the byte. The ATtiny85's
// console only sends: a pin driven bit by bit, 8N1 (the target's "consoleTx", this file's chipsharp_console_write), and
// there is nothing that receives. So Write sends the bytes as they are on that pin, each gone when it returns, and Read
// finds nothing. A program that calls these owns the pin: its build has chipsharp_console_port.h, and this file's
// chipsharp_failure_write writes nothing then.
//
//   ChipSharp_Runtime_ConsolePortOpen       the console's pin high (the line idle), as before the first write
//   ChipSharp_Runtime_ConsolePortWrite      the bytes, bit by bit, as they are (in RAM or in flash: an address with bit
//                                           15 set, the program's constants)
//   ChipSharp_Runtime_ConsolePortRead       0: no byte ever arrives
//   ChipSharp_Runtime_ConsolePortAvailable  0
//   ChipSharp_Runtime_ConsolePortFlush      nothing to wait for: each byte has gone when Write returns
//   ChipSharp_Runtime_ConsolePortConnected  1: the pin cannot tell whether anything listens

#if __has_include("chipsharp_console_port.h")
void ChipSharp_Runtime_ConsolePortOpen(void)
{
    chipsharp_console_write(0, 0); // the pin set up, nothing sent
}

void ChipSharp_Runtime_ConsolePortWrite(const chipsharp_u8 *data, chipsharp_i32 count)
{
    if (count > 0)
    {
        chipsharp_console_write((const char *)data, (chipsharp_count)count);
    }
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortRead(chipsharp_u8 *data, chipsharp_i32 count)
{
    (void)data;
    (void)count;
    return 0;
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortAvailable(void)
{
    return 0;
}

void ChipSharp_Runtime_ConsolePortFlush(void)
{
}

chipsharp_i32 ChipSharp_Runtime_ConsolePortConnected(void)
{
    return 1;
}
#endif
