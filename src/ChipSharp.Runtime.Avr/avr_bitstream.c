// ChipSharp runtime for the AVRs: bit streams (ChipSharp.Hardware.Bitstream), a pin driven by a loop counted in the
// clock's cycles, with interrupts off, for parts that take their data as pulses on one wire (WS2812, SK6812 and their
// kin). An AVR has no peripheral that times a pin bit by bit (the RP2040's PIO, the ESP32s' RMT), and its SPI clock
// misses a WS2812's (ChipSharp.Components' Ws2812 says why): the CPU makes each edge itself, every instruction's cycles
// counted, as Adafruit's NeoPixel library and light_ws2812 do on these chips.
//
// Freestanding, like avr_runtime.c. Shared by the ATmega328P, the ATmega32U4 and the ATtiny85, which each write the
// header beside it (avr_bitstream_chip.h: AvrRuntime.Bitstream) from the board's clock and file: the chip and board as
// the messages name them, its pin numbers, how its loops write the port and each loop's times. The loops themselves are
// avr_bitstream.S. Each chip's runtime defines chipsharp_pin_port (a pin's PINx data address and mask, 0 for no pin;
// the ATtiny85, with port B alone, chipsharp_pin_mask) and chipsharp_hardware_failure (the stop with a message, the
// chip's failures file). The linker keeps none of it in a program that does not call Bitstream.
//
// The loops. Two shapes of bit, picked once for the clock by AvrRuntime.NearestShape: one nearest the WS2812B-V5's and
// the SK6812's times (300, 625 and 1250 ns: Ws2812Pin's Ws2812Timing.V5), one nearest the earlier WS2812B's (400, 800
// and 1250 ns: Ws2812Timing.Classic). Every bit of a loop is exactly as many cycles as the next, a byte's last one too,
// so every bit has the same times:
//
//   clock      store   V5: 0 high, 1 high, bit           classic: 0 high, 1 high, bit   loop
//   16 MHz     ST      5, 10, 20 cycles: 313, 625, 1250  6, 13, 20: 375, 813, 1250 ns   a bit at a time
//   16.5 MHz   OUT     5, 10, 20: 303, 606, 1212         7, 13, 21: 424, 788, 1273      a bit at a time
//   8 MHz      OUT     2, 5, 10: 250, 625, 1250          3, 6, 10: 375, 750, 1250       a byte's 8 bits written out
//
// Every time is inside the table of the part its shape is for, at the clock's nominal frequency: the WS2812B-V5's (T0H
// 220 to 380 ns, T0L, T1H and T1L 580 ns to 1 us) and the SK6812's (0.3, 0.9, 0.6 and 0.6 us, each +- 0.15 us) for the
// first, the earlier WS2812B's (0.4, 0.85, 0.8 and 0.45 us, each +- 150 ns) for the other (Ws2812.cs cites each
// datasheet). A clock's error moves them all alike: an internal RC oscillator's (atmega328p-bare's, the ATtiny85's 8
// MHz, whose factory calibration attiny85.json gives as 10% at most) more than a crystal's; at 8 MHz a chip 7% fast
// makes the V5 shape's 1 high 584 ns, the table's 580 at 7.7%.
//
// How a loop writes the port: with ST through Z (2 cycles, AVR Instruction Set Manual DS40002198C, Table 6-116) when
// that makes the same shapes as OUT would, so that one loop of each shape serves every port (at 16 MHz); else with OUT
// (1 cycle, Table 6-84), whose I/O address is part of the instruction: a loop of each shape for each of the chip's ports
// (the ATmega328P at 8 MHz: ports B, C and D, six loops; the ATtiny85 has port B alone). The loop writes the whole
// PORTx: its value with the pin high and with it low, read once interrupts are off, so the port's other pins keep their
// levels (nothing else runs meanwhile).
//
//   ChipSharp_Runtime_BitstreamOpen    Bitstream.Open: the pin checked (one the runtime drives: pin_port), then the
//                                      times: the shape picked whose four times (a 0's high and low, a 1's high and
//                                      low) are nearest them, each within 150 ns (the earlier WS2812B's and the
//                                      SK6812's tolerance), and a reset of 65.535 ms at most (two bytes a pin); the pin
//                                      an output, low. Any number of pins, each with its shape and reset. The same pin
//                                      and times again change nothing but the reset (the pin made an output, low, again,
//                                      should Pin have changed it).
//   ChipSharp_Runtime_BitstreamWrite   Bitstream.Write: interrupts off, PORTx read, the bytes sent by the pin's loop,
//                                      interrupts back as they were; then the reset slept through
//                                      (ChipSharp_Runtime_DelayMicroseconds), the line low from the last bit on. The
//                                      bytes must be in RAM (a stackalloc'd span, a static array): the loop reads them
//                                      with LD, and a program's constants in flash (an address with bit 15 set, see
//                                      ChipSharp.Backend.Llvm's LlvmFlash) would need LPM, a cycle longer, which no slot
//                                      of the 8 MHz loops has room for.
//
// Interrupts wait while the bits go: 24 bits an LED, 30 us at 1.25 us a bit (a 16-LED ring 480 us). The clock's
// overflow interrupt then comes late, not lost, as long as a write is shorter than a round of its timer: Timer1's 32.8
// ms on the ATmega328P (65.5 ms at 8 MHz) and the ATmega32U4, Timer0's 2.05 ms on the ATtiny85 at 8 MHz (some 68
// LEDs), 0.99 ms at 16.5 MHz (some 34); a longer chain makes the clock lose a round. A serial port's receiver holds two
// bytes and a third in its shift register: at 115200 baud, bytes that arrive during a write longer than some 260 us (8
// LEDs) may be lost, as with Adafruit's library.
//
// A pin the runtime does not drive, times no loop makes, a pin written before Bitstream.Open and bytes in flash stop
// the program (chipsharp_hardware_failure) with a message that says what to do. At a clock no loop is made for (below
// 8 MHz: the header's AVR_BITSTREAM_NONE, which chipsharp check refuses first by the chip's "bitstream.clockHz"),
// Bitstream.Open stops the program, saying so.

#include "chipsharp_hardware.h"
#include "avr_bitstream_chip.h"

typedef unsigned char u8;
typedef unsigned int u16;
typedef long i32;
typedef unsigned long u32;

#define REG(address) (*(volatile u8 *)(u16)(address))

#define SREG 0x5f

// A port's registers from its PINx's data address: DDRx follows it, PORTx after (every AVR's layout)
#define DDR_OF(pin_register) ((u16)(pin_register) + 1u)
#define PORT_OF(pin_register) ((u16)(pin_register) + 2u)

// The furthest a loop's time may be from the one asked for, in nanoseconds (AvrRuntime.BitstreamToleranceNanoseconds)
#define TOLERANCE_NS 150
// The longest reset kept, in nanoseconds: 65535 us (two bytes a pin)
#define RESET_MAX_NS 65535000l
// A bit this long or longer is more than 2 * 150 ns longer than any loop's (each within 150 ns of 1250 ns)
#define SHORT_PERIOD 4000

typedef const __flash char flash_char;

// Text in flash, in a section of its own (LLVM puts every __flash constant of a file in one .progmem.data, which the
// linker would keep whole for any one of them).
#define TEXT_OF(name) #name
#define SECTION_NAME(number) ".progmem.data.chipsharp_bitstream" TEXT_OF(number)
#define FLASH(text)                                                                                                    \
    (__extension__({                                                                                                   \
        static const __flash char flash_text[] __attribute__((section(SECTION_NAME(__COUNTER__)))) = text;             \
        flash_text;                                                                                                    \
    }))

// In the chip's failures file and runtime file.
__attribute__((noreturn)) void chipsharp_hardware_failure(flash_char *text, i32 n0, i32 n1, i32 n2, i32 n3);

// The PINx data address of pin's port and its mask there; 0 for a pin the runtime does not drive. The chip runtime's
// chipsharp_pin_port, or on a chip with one port its function of a pin's mask (the ATtiny85's chipsharp_pin_mask).
#ifdef AVR_BITSTREAM_PIN_MASK
u8 AVR_BITSTREAM_PIN_MASK(i32 pin);

static u8 pin_port(i32 pin, u8 *mask)
{
    *mask = AVR_BITSTREAM_PIN_MASK(pin);
    return *mask != 0 ? AVR_BITSTREAM_PORT0 : 0;
}
#else
u8 chipsharp_pin_port(i32 pin, u8 *mask);
#define pin_port chipsharp_pin_port
#endif

// Each pin's bit stream: 0 while it is none, else 1 + its loop's shape (0 the V5's, 1 the earlier WS2812B's).
static u8 stream_shape[AVR_BITSTREAM_PIN_COUNT];

#ifndef AVR_BITSTREAM_NONE

// The microseconds the line stays low after a write, each pin's.
static u16 stream_reset[AVR_BITSTREAM_PIN_COUNT];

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

// The loops (avr_bitstream.S): count bytes from data on the port, each bit PORTx = high, then its level, then low;
// levels has PORTx with the pin high in its low byte, with it low in its high byte. port is PORTx's data address (ST);
// a loop that writes with OUT has its port in its instructions.
typedef void loop_function(const u8 *data, volatile u8 *port, u16 count, u16 levels);

#if AVR_BITSTREAM_STORE == 2
loop_function avr_bitstream_v5_0, avr_bitstream_classic_0;
#else
#define LOOPS(index) loop_function avr_bitstream_v5_##index, avr_bitstream_classic_##index;
LOOPS(0)
#if AVR_BITSTREAM_PORTS > 1
LOOPS(1)
#endif
#if AVR_BITSTREAM_PORTS > 2
LOOPS(2)
#endif
#if AVR_BITSTREAM_PORTS > 3
LOOPS(3)
#endif
#if AVR_BITSTREAM_PORTS > 4
LOOPS(4)
#endif
#if AVR_BITSTREAM_PORTS > 5
#error "avr_bitstream.c has loops for 5 ports at most"
#endif
#endif

// The bytes on the port whose PINx is pin_register, by the loop of shape.
static void send(u8 shape, u8 pin_register, const u8 *data, u16 count, u16 levels)
{
    volatile u8 *port = (volatile u8 *)PORT_OF(pin_register);
#if AVR_BITSTREAM_STORE == 2
    (shape ? avr_bitstream_classic_0 : avr_bitstream_v5_0)(data, port, count, levels);
#else
#define SEND(index)                                                                                                    \
    if (pin_register == AVR_BITSTREAM_PORT##index)                                                                     \
    {                                                                                                                  \
        (shape ? avr_bitstream_classic_##index : avr_bitstream_v5_##index)(data, port, count, levels);                 \
        return;                                                                                                        \
    }
    SEND(0)
#if AVR_BITSTREAM_PORTS > 1
    SEND(1)
#endif
#if AVR_BITSTREAM_PORTS > 2
    SEND(2)
#endif
#if AVR_BITSTREAM_PORTS > 3
    SEND(3)
#endif
#if AVR_BITSTREAM_PORTS > 4
    SEND(4)
#endif
#endif
}

static int magnitude(int value)
{
    return value < 0 ? -value : value;
}

// The largest distance of a loop's four times from the ones asked for, the times below SHORT_PERIOD (so 16 bits do): a
// 0's high (zero_high against loop_zero), a 1's high, and their lows, which are the bit less the high, so that a low's
// distance is the bits' less the high's. Not inlined: Open calls it for each shape (this way the smaller).
__attribute__((noinline)) static int error(int zero_high, int one_high, int period, int loop_zero, int loop_one,
    int loop_bit)
{
    int zero = zero_high - loop_zero;
    int one = one_high - loop_one;
    int bit = period - loop_bit;
    int worst = magnitude(zero);
    int other = magnitude(bit - zero);
    worst = other > worst ? other : worst;
    other = magnitude(one);
    worst = other > worst ? other : worst;
    other = magnitude(bit - one);
    return other > worst ? other : worst;
}

// The loop for the times: 0 the V5's, 1 the earlier WS2812B's, whichever has its four times nearer those asked for,
// each within 150 ns; 2 when neither does. Times out of order (0 < zeroHigh < oneHigh < period) are no loop's, nor a bit
// of SHORT_PERIOD or more, more than 2 * 150 ns longer than either loop's (a 0's high and low add up to the bit, so one
// of them would be more than 150 ns off): every time compared fits 16 bits.
static u8 shape_of(i32 zero_high, i32 one_high, i32 period)
{
    if (zero_high <= 0 || one_high <= zero_high || period <= one_high || period >= SHORT_PERIOD)
    {
        return 2;
    }

    int v5 = error((int)zero_high, (int)one_high, (int)period, AVR_BITSTREAM_V5_ZERO_NS, AVR_BITSTREAM_V5_ONE_NS,
        AVR_BITSTREAM_V5_BIT_NS);
    int classic = error((int)zero_high, (int)one_high, (int)period, AVR_BITSTREAM_CLASSIC_ZERO_NS,
        AVR_BITSTREAM_CLASSIC_ONE_NS, AVR_BITSTREAM_CLASSIC_BIT_NS);
    u8 shape = classic < v5;
    return (shape ? classic : v5) > TOLERANCE_NS ? 2 : shape;
}

#endif

void ChipSharp_Runtime_BitstreamOpen(i32 pin, i32 zero_high, i32 one_high, i32 period, i32 reset)
{
    u8 mask;
    u8 pin_register = (u32)pin < AVR_BITSTREAM_PIN_COUNT ? pin_port(pin, &mask) : 0;
    if (pin_register == 0)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: Pin {0} cannot be a bit stream: on " AVR_BITSTREAM_BOARD
            " it is one of " AVR_BITSTREAM_PINS ". (Parameter 'pin')"), pin, 0, 0, 0);
    }

#ifdef AVR_BITSTREAM_NONE
    chipsharp_hardware_failure(FLASH("System.ArgumentException: The " AVR_BITSTREAM_CHIP " at " AVR_BITSTREAM_CLOCK
        " cannot make a bit stream: its loop, counted in the clock's cycles, needs 8 MHz or more, not times {0}, {1}, {2} "
        "and {3}. (Parameter 'period')"), zero_high, one_high, period, reset);
#else
    u8 shape = shape_of(zero_high, one_high, period);
    if (shape > 1 || reset < 0 || reset > RESET_MAX_NS)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: The " AVR_BITSTREAM_CHIP " at " AVR_BITSTREAM_CLOCK
            " makes a bit stream's zeroHigh, oneHigh and period " AVR_BITSTREAM_TIMES ", within 150 ns, and a reset of 0 "
            "to 65535000 ns: not {0}, {1}, {2} and {3}. (Parameter 'period')"), zero_high, one_high, period, reset);
    }

    u16 microseconds = (u16)(((u32)reset + 999ul) / 1000ul);

    // the pin an output, low: PORTx's bit cleared first, then DDRx's set, so that it never drives high
    u8 sreg = interrupts_off();
    REG(PORT_OF(pin_register)) &= (u8)~mask;
    REG(DDR_OF(pin_register)) |= mask;
    stream_shape[pin] = (u8)(1u + shape);
    stream_reset[pin] = microseconds;
    interrupts_back(sreg);
#endif
}

void ChipSharp_Runtime_BitstreamWrite(i32 pin, const u8 *data, i32 count)
{
    u8 mask;
    u8 pin_register = (u32)pin < AVR_BITSTREAM_PIN_COUNT && stream_shape[pin] != 0 ? pin_port(pin, &mask) : 0;
    if (pin_register == 0)
    {
        chipsharp_hardware_failure(FLASH("System.InvalidOperationException: Pin {0} is not a bit stream: call "
            "Bitstream.Open first."), pin, 0, 0, 0);
    }

    if (count <= 0)
    {
        return;
    }

    if (((u16)data & 0x8000u) != 0)
    {
        chipsharp_hardware_failure(FLASH("System.ArgumentException: Bitstream.Write sends bytes from RAM, not flash: copy "
            "constant ones into a stackalloc'd span first. (Parameter 'data')"), 0, 0, 0, 0);
    }

#ifndef AVR_BITSTREAM_NONE
    u8 sreg = interrupts_off();
    u8 now = REG(PORT_OF(pin_register));
    u16 levels = (u16)(u8)(now & (u8)~mask) << 8 | (u8)(now | mask);
    send((u8)(stream_shape[pin] - 1u), pin_register, data, (u16)count, levels);
    interrupts_back(sreg);
    ChipSharp_Runtime_DelayMicroseconds((i32)stream_reset[pin]);
#else
    (void)data;
#endif
}
