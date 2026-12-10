// ChipSharp runtime for the Microchip ATmega32U4 at 16 MHz (the Arduino Leonardo's and Micro's chip, and the Pro
// Micro's): what this chip needs on top of the AVR runtime (src/ChipSharp.Runtime.Avr: start-up, the vector table, the
// math helpers, the stops). Not yet tried on a real board.
//
// Freestanding: no C library, no avr-libc, and no header but ChipSharp's hardware contract (chipsharp_hardware.h), which
// this file and the others of the atmega32u4 runtime implement, and the board's (atmega32u4_board.h, which the runtime
// writes). Register addresses and bits are from the ATmega16U4/32U4 datasheet (Atmel-7766J, 04/2016; its register
// summary, chapter 31), as data addresses (what LD and ST reach: the I/O registers at 0x20-0x5f, the extended ones at
// 0x60-0xff). A C# int is 32 bits, a long in AVR's C, whose int has 16.
//
//   chipsharp_chip_init                start-up (chipsharp_start, avr_runtime.c, calls it before the program, with
//                                      interrupts still off): the clock undivided, the watchdog off, JTAG off its pins,
//                                      Timer1 counting the clock, the USB port on (atmega32u4_usb.c)
//   ChipSharp_Runtime_Pin...           ChipSharp.Hardware.Pin by the Leonardo's (Arduino's) pin numbers: 0-23 and 30 (the
//                                      table below); other numbers are ignored (and read as low). Input is high
//                                      impedance, with no pull-up; Input(pin, Pull.Up) sets its bit of PORTx (the chip has
//                                      no pull-down). Pins on the Pro Micro's LEDs (17, 30) light them when low
//   ChipSharp_Runtime_PinLow, Release  Pin.Low and Pin.Release, for an open-drain line (1-Wire, DHT), and Pin.PulseIn: the
//   ChipSharp_Runtime_PinPulseIn       port and the mask of a pin from a table in flash, in a few instructions each
//   ChipSharp_Runtime_Interrupts...    ChipSharp.Hardware.Interrupts: SREG's I bit (cli), and back as it was
//   ChipSharp_Runtime_Delay...         ChipSharp.Hardware.Timing: waits, watching Timer1, a few microseconds more than given
//   ChipSharp_Runtime_Clock...         the clock (DateTime.Now, Clock.Start) and the uptime (Stopwatch,
//                                      Environment.TickCount), from Timer1's count of half microseconds
//   ChipSharp_Runtime_Register...      ChipSharp.Hardware.Registers: one byte at that data address (the value's low 8 bits)
//   chipsharp_console_write            where Console.Write and Console.WriteLine write (their text comes from
//                                      chipsharp_console.c): the USB console, a CDC serial port (atmega32u4_usb.c)
//   chipsharp_failure_write,           where the AVR runtime's failure messages go (avr_failures.c, .NET's "Unhandled
//   chipsharp_before_halt              exception. ..."), the same USB console; and what runs before the program stops:
//                                      what the console and USART1 hold goes out, and the USB port stays on, so that
//                                      the PC can still reset the chip into its bootloader (atmega32u4_usb.c)
//   chipsharp_interrupt                where the runtime's interrupts come (atmega32u4_interrupts.S), to the handler the
//                                      runtime file that uses each interrupt put in chipsharp_interrupt_hooks
//
// The clock is the Uno's (atmega328p_runtime.c): Timer1 counts 16 MHz / 8, two counts a microsecond, from 0 to 0xffff and
// round again (normal mode), and its overflow interrupt (TIMER1_OVF, __vector_20 here: DS Table 9-1, vector 21) counts
// the rounds in 32 bits. Timer1's compare B is the timer event's (atmega32u4_events.c), compare A D9's PWM's
// (atmega32u4_pwm.c); Timer0 and Timer3 make the other PWM outputs' (D3, D11, D5).

#include "chipsharp_hardware.h"
#include "atmega32u4_board.h"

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
#define WDTCSR 0x60
#define WDTCSR_WDCE 0x10u
#define WDTCSR_WDE 0x08u
#define CLKPR 0x61
#define CLKPR_CLKPCE 0x80u

#define TIFR1 0x36
#define TIFR1_TOV1 0x01u
#define TIMSK1 0x6f
#define TIMSK1_TOIE1 0x01u
#define TCCR1A 0x80
#define TCCR1B 0x81
#define TCCR1B_CLOCK_8 0x02u // CS11: clk/8
#define TCNT1L 0x84
#define TCNT1H 0x85

// The pins' registers: PINx (reads the pins; a 1 written toggles the output), DDRx (1: an output), PORTx (the level
// driven, or the pull-up of an input), for port B at 0x23, C at 0x26, D at 0x29, E at 0x2c, F at 0x2f.
#define PORT_B 0x23u
#define PORT_C 0x26u
#define PORT_D 0x29u
#define PORT_E 0x2cu
#define PORT_F 0x2fu
#define PIN_REGISTER 0u
#define DDR_REGISTER 1u
#define PORT_REGISTER 2u
#define PIN_COUNT 31

// In atmega32u4_usb.c.
void chipsharp_usb_start(void);
void chipsharp_usb_write(const char *bytes, unsigned int count, u8 from_program);
void chipsharp_usb_before_halt(void);

// In atmega32u4_uart.c: what USART1 still sends goes out.
void chipsharp_usart1_finish(void);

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

// The rounds Timer1 has counted: TIMER1_OVF adds one each time it goes from 0xffff to 0.
static volatile u32 rounds;

__attribute__((signal)) void __vector_20(void)
{
    rounds++;
}

void chipsharp_chip_init(void)
{
    // The clock undivided, as Caterina leaves it (CLKPR: CLKPCE, then the prescaler within 4 cycles; DS 6.11.4), should
    // the program run without it (CKDIV8 programmed). The watchdog off: a watchdog reset leaves it on, at its shortest
    // time, and WDRF set keeps WDE on (DS 8.11.1: WDRF cleared first, then WDCE and WDE, then 0 within 4 cycles). JTAG off
    // its pins, PF4-PF7 (A3-A0), should the JTAGEN fuse be programmed (MCUCR's JTD written twice within 4 cycles; DS
    // 26.5.1); the Pro Micro's fuses (high 0xD8) have it unprogrammed already.
    __asm__ volatile(
        "sts %[clkpr], %[enable]\n\t"
        "sts %[clkpr], __zero_reg__\n\t"
        :
        : [clkpr] "n"(CLKPR), [enable] "r"((u8)CLKPR_CLKPCE)
        : "memory");
    REG(MCUSR) &= (u8)~MCUSR_WDRF;
    __asm__ volatile(
        "sts %[wdtcsr], %[change]\n\t"
        "sts %[wdtcsr], __zero_reg__\n\t"
        :
        : [wdtcsr] "n"(WDTCSR), [change] "r"((u8)(WDTCSR_WDCE | WDTCSR_WDE))
        : "memory");
    __asm__ volatile(
        "in r24, 0x35\n\t"
        "ori r24, 0x80\n\t"
        "out 0x35, r24\n\t"
        "out 0x35, r24\n\t"
        :
        :
        : "r24", "memory");

    REG(TCCR1A) = 0; // normal mode: 0 to 0xffff, then 0 again
    REG(TCNT1H) = 0; // the high byte first: it goes through Timer1's temporary register
    REG(TCNT1L) = 0;
    REG(TIFR1) = TIFR1_TOV1; // write 1 to clear
    REG(TIMSK1) = TIMSK1_TOIE1;
    REG(TCCR1B) = TCCR1B_CLOCK_8;

    chipsharp_usb_start();
}

// The clock now, with interrupts off: the rounds, and Timer1's count. Timer1's 16-bit registers are read through a
// temporary register, TCNT1L first (which latches TCNT1H); and a round Timer1 has just finished, whose interrupt has not
// come yet (interrupts are off, or this runs in a handler), is counted here: the overflow flag is set, and the count is
// low.
void chipsharp_clock_read(u32 *rounds_now, u16 *count_now)
{
    u8 sreg = interrupts_off();
    u8 low = REG(TCNT1L);
    u8 high = REG(TCNT1H);
    u32 counted = rounds;
    if ((REG(TIFR1) & TIFR1_TOV1) != 0 && high < 0x80u)
    {
        counted++;
    }

    interrupts_back(sreg);
    *rounds_now = counted;
    *count_now = (u16)high << 8 | low;
}

// Half microseconds since start-up, all 48 bits.
static u64 half_microseconds(void)
{
    u32 counted;
    u16 count;
    chipsharp_clock_read(&counted, &count);
    return (u64)counted << 16 | count;
}

// Timer1's count alone, in a few instructions: what the delays watch, and the USB port's time limits.
u16 chipsharp_timer1_count(void)
{
    u8 sreg = interrupts_off();
    u8 low = REG(TCNT1L);
    u8 high = REG(TCNT1H);
    interrupts_back(sreg);
    return (u16)high << 8 | low;
}

// Microseconds since start-up, their low 32 bits (they go round after 71 minutes): the timer event's time.
u32 chipsharp_clock_microseconds(void)
{
    u32 counted;
    u16 count;
    chipsharp_clock_read(&counted, &count);
    return counted << 15 | count >> 1;
}

// ---- Pins --------------------------------------------------------------------------------------------------------

// The port (the address of its PINx) and the mask of each pin by the Leonardo's numbers (Arduino's leonardo variant,
// pins_arduino.h: digital_pin_to_port_PGM and digital_pin_to_bit_mask_PGM; SparkFun's promicro variant has the same),
// in flash. 24-29 are the variant's second numbers of D4, D6, D8, D9, D10 and D12 (its A6-A11): no pins here (port 0).
static const __flash u8 line_ports[PIN_COUNT] = {
    PORT_D, PORT_D, PORT_D, PORT_D, PORT_D, PORT_C, PORT_D, PORT_E, // D0-D7: PD2 PD3 PD1 PD0 PD4 PC6 PD7 PE6
    PORT_B, PORT_B, PORT_B, PORT_B, PORT_D, PORT_C,                 // D8-D13: PB4 PB5 PB6 PB7 PD6 PC7
    PORT_B, PORT_B, PORT_B, PORT_B,                                 // D14-D17: PB3 (MISO) PB1 (SCK) PB2 (MOSI) PB0 (SS)
    PORT_F, PORT_F, PORT_F, PORT_F, PORT_F, PORT_F,                 // A0-A5 (D18-D23): PF7 PF6 PF5 PF4 PF1 PF0
    0, 0, 0, 0, 0, 0,                                               // 24-29: none
    PORT_D,                                                         // D30: PD5 (the TX LED)
};

static const __flash u8 line_masks[PIN_COUNT] = {
    0x04, 0x08, 0x02, 0x01, 0x10, 0x40, 0x80, 0x40,
    0x10, 0x20, 0x40, 0x80, 0x40, 0x80,
    0x08, 0x02, 0x04, 0x01,
    0x80, 0x40, 0x20, 0x10, 0x02, 0x01,
    0, 0, 0, 0, 0, 0,
    0x20,
};

// The port (the address of its PINx) and the mask of pin: port 0 for a number the chip does not have.
static u8 pin_port(i32 pin, u8 *mask)
{
    if ((u32)pin >= PIN_COUNT)
    {
        return 0;
    }

    *mask = line_masks[(u8)pin];
    return line_ports[(u8)pin];
}

// The same for atmega32u4_events.c.
u8 chipsharp_pin_port(i32 pin, u8 *mask)
{
    return pin_port(pin, mask);
}

// Sets (high) or clears the bits of mask in a pin register, with interrupts off: a handler may change the same port.
static void change(u8 address, u8 mask, u8 high)
{
    u8 sreg = interrupts_off();
    REG(address) = high ? REG(address) | mask : REG(address) & (u8)~mask;
    interrupts_back(sreg);
}

// Pin.Output: DDRx's bit alone, so the pin drives what PORTx's bit holds, as on the Uno (atmega328p_runtime.c): an
// output keeps its level, a pin made one drives the level last written (low from start-up: a Pro Micro LED lights).
void ChipSharp_Runtime_PinOutput(i32 pin)
{
    u8 mask;
    u8 port = pin_port(pin, &mask);
    if (port != 0)
    {
        change(port + DDR_REGISTER, mask, 1);
    }
}

// Pin.Input: the pin stops driving, with no pull-up (PORTx low); Read reads it.
void ChipSharp_Runtime_PinInput(i32 pin)
{
    u8 mask;
    u8 port = pin_port(pin, &mask);
    if (port != 0)
    {
        change(port + DDR_REGISTER, mask, 0);
        change(port + PORT_REGISTER, mask, 0);
    }
}

// Pin.Input(pin, pull): 0 none, 1 the pull-up (PORTx high on an input). The chip has no pull-down: any other pull leaves
// the pin with none (chipsharp check refuses a constant Pull.Down).
void ChipSharp_Runtime_PinInputPull(i32 pin, i32 pull)
{
    ChipSharp_Runtime_PinInput(pin);
    if (pull == 1)
    {
        u8 mask;
        u8 port = pin_port(pin, &mask);
        if (port != 0)
        {
            change(port + PORT_REGISTER, mask, 1);
        }
    }
}

// A bool arrives as an int; anything but 0 is high. PORTx's bit: an output's level at once, an input's for Output.
void ChipSharp_Runtime_PinWrite(i32 pin, i32 high)
{
    u8 mask;
    u8 port = pin_port(pin, &mask);
    if (port != 0)
    {
        change(port + PORT_REGISTER, mask, high != 0);
    }
}

// A 1 written to PINx toggles the bit of PORTx, in one write: nothing to keep from a handler.
void ChipSharp_Runtime_PinToggle(i32 pin)
{
    u8 mask;
    u8 port = pin_port(pin, &mask);
    if (port != 0)
    {
        REG(port + PIN_REGISTER) = mask;
    }
}

// Returns a bool as 0 or 1: PINx's bit.
i32 ChipSharp_Runtime_PinRead(i32 pin)
{
    u8 mask;
    u8 port = pin_port(pin, &mask);
    return port != 0 && (REG(port + PIN_REGISTER) & mask) != 0;
}

// ---- Open drain and pulses ---------------------------------------------------------------------------------------

// Pin.Low: PORTx's bit first (the pull-up off, or the latch low), then DDRx's: the pin drives low, never high on its way.
void ChipSharp_Runtime_PinLow(i32 pin)
{
    u8 mask;
    u8 port = pin_port(pin, &mask);
    if (port == 0)
    {
        return;
    }

    u8 sreg = interrupts_off();
    REG(port + PORT_REGISTER) &= (u8)~mask;
    REG(port + DDR_REGISTER) |= mask;
    interrupts_back(sreg);
}

// Pin.Release: DDRx's bit first (the pin lets go: the line's resistor takes it high), then PORTx's (the pull-up on).
void ChipSharp_Runtime_PinRelease(i32 pin)
{
    u8 mask;
    u8 port = pin_port(pin, &mask);
    if (port == 0)
    {
        return;
    }

    u8 sreg = interrupts_off();
    REG(port + DDR_REGISTER) &= (u8)~mask;
    REG(port + PORT_REGISTER) |= mask;
    interrupts_back(sreg);
}

// Pin.PulseIn, as the Uno's (atmega328p_runtime.c): three waits on PINx's bit (the pin leaves the level, reaches it,
// leaves it again), each turn reading Timer1's count just before the pin, the half microseconds added up in 32 bits.
i32 ChipSharp_Runtime_PinPulseIn(i32 pin, i32 high, i32 timeout)
{
    u8 mask;
    u8 port = pin_port(pin, &mask);
    if (port == 0 || timeout <= 0)
    {
        return 0;
    }

    volatile u8 *in = (volatile u8 *)(u16)port;
    u8 level = high != 0 ? mask : 0;
    u32 limit = (u32)timeout << 1;
    u32 waited = 0;
    u32 start = 0;
    u16 last = chipsharp_timer1_count();
    for (u8 phase = 0; phase < 3; phase++)
    {
        u8 wanted = phase == 1 ? level : (u8)(level ^ mask);
        for (;;)
        {
            u16 now = chipsharp_timer1_count();
            u8 seen = *in & mask;
            waited += (u16)(now - last);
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

    return (i32)((waited - start) >> 1);
}

// ---- Interrupts off ----------------------------------------------------------------------------------------------

// Interrupts.Off: SREG as it was (its I bit, 0x80, says whether interrupts were on), with interrupts off; Restore puts it
// back. The USB port's interrupts wait meanwhile: a host gives a device some time to answer, but not for ever.
i32 ChipSharp_Runtime_InterruptsOff(void)
{
    return interrupts_off();
}

void ChipSharp_Runtime_InterruptsRestore(i32 state)
{
    interrupts_back((u8)state);
}

// ---- Timing ------------------------------------------------------------------------------------------------------

// Waits until count half microseconds have passed since Timer1's count was from, and returns Timer1's count then, in
// steps of 8 ms, as the Uno's (atmega328p_runtime.c).
static u16 wait(u16 from, u32 count)
{
    for (;;)
    {
        u16 step = count > 0x4000u ? 0x4000u : (u16)count;
        while ((u16)(chipsharp_timer1_count() - from) < step)
        {
        }

        from += step;
        count -= step;
        if (count == 0)
        {
            return from;
        }
    }
}

void ChipSharp_Runtime_DelayMicroseconds(i32 microseconds)
{
    u16 from = chipsharp_timer1_count();
    if (microseconds > 0)
    {
        wait(from, ((u32)microseconds << 1) + 1u); // at most 2^32 - 1
    }
}

void ChipSharp_Runtime_DelayMilliseconds(i32 milliseconds)
{
    u16 from = chipsharp_timer1_count();
    u32 left = milliseconds > 0 ? (u32)milliseconds : 0u;
    u32 more = 1;
    while (left > 0)
    {
        u32 step = left > 1000000u ? 1000000u : left;
        from = wait(from, step * 2000u + more);
        more = 0;
        left -= step;
    }
}

// ---- The clock and the uptime ------------------------------------------------------------------------------------

// The software clock, in DateTime's ticks of 100 ns: the date it was given (Clock.Start), or 1 January 2000 until it is
// given one, and the clock's count then.
static i64 clock_ticks = 630822816000000000LL;
static u64 clock_start;

i64 ChipSharp_Runtime_ClockUtcTicks(void)
{
    u8 sreg = interrupts_off();
    i64 ticks = clock_ticks;
    u64 since = half_microseconds() - clock_start;
    interrupts_back(sreg);
    return ticks + (i64)((since << 2) + since);
}

i64 ChipSharp_Runtime_ClockLocalTicks(void)
{
    return ChipSharp_Runtime_ClockUtcTicks();
}

void ChipSharp_Runtime_ClockStart(i64 ticks)
{
    u8 sreg = interrupts_off();
    clock_ticks = ticks;
    clock_start = half_microseconds();
    interrupts_back(sreg);
}

i64 ChipSharp_Runtime_ClockTimestamp(void)
{
    return (i64)(half_microseconds() >> 1);
}

i64 ChipSharp_Runtime_ClockFrequency(void)
{
    return 1000000;
}

i64 ChipSharp_Runtime_ClockElapsedTicks(i64 start, i64 end)
{
    i64 difference = end - start;
    return (difference << 3) + (difference << 1);
}

i64 ChipSharp_Runtime_ClockTickCount64(void)
{
    return (i64)(half_microseconds() / 2000u);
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

// ---- The console and the failures --------------------------------------------------------------------------------

// Console.Write and Console.WriteLine (chipsharp_console.c) write here: text as UTF-8 bytes, in RAM or in flash (an
// address with bit 15 set, see ChipSharp.Backend.Llvm's LlvmFlash), to the USB console.
void chipsharp_console_write(const char *bytes, unsigned int count)
{
    chipsharp_usb_write(bytes, count, 1);
}

// The AVR runtime's failure messages (avr_failures.c), and the peripherals' (atmega32u4_failures.c), come here a piece
// at a time, in RAM; then chipsharp_halt_failure stops the program, after chipsharp_before_halt. Nowhere in a program
// that owns the console's port (ChipSharp.Hardware.ConsolePort, atmega32u4_usb.c: its build has
// chipsharp_console_port.h).
void chipsharp_failure_write(const char *text, unsigned int count)
{
#if __has_include("chipsharp_console_port.h")
    (void)text;
    (void)count;
#else
    chipsharp_usb_write(text, count, 0);
#endif
}

// Before the program stops (it ended, or failed): what USART1 is still sending goes out, then the USB console's
// (atmega32u4_usb.c), which keeps the USB port answering the PC from then on: it does not return while the port is on.
void chipsharp_before_halt(void)
{
    chipsharp_usart1_finish();
    chipsharp_usb_before_halt();
}

// ---- The runtime's interrupts ------------------------------------------------------------------------------------

// The handlers of the interrupts atmega32u4_interrupts.S takes, by kind: the pins' (INT0-INT3, INT6, PCINT0), the timer
// event's (TIMER1_COMPB), USART1's receiving (USART1_RX) and the edges of D9's PWM (TIMER1_COMPA, atmega32u4_pwm.c). The
// file of each puts its handler here when the program first uses it, so that a program that does not has none of them.
void (*volatile chipsharp_interrupt_hooks[4])(u8 source);

// atmega32u4_interrupts.S comes here, with registers and SREG saved, interrupts off: source is 0-3 for INT0-INT3, 4
// INT6, 5 PCINT0, 6 TIMER1_COMPB, 7 USART1_RX, 8 TIMER1_COMPA.
void chipsharp_interrupt(u8 source)
{
    void (*hook)(u8) = chipsharp_interrupt_hooks[source < 6 ? 0 : source - 5];
    if (hook != 0)
    {
        hook(source);
    }
}
