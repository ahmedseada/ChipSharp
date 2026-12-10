// ChipSharp runtime, shared: the sign that the program closes a serial port or finds its speed (ChipSharp.Hardware.Uart's
// Close and DetectBaud), and the part of DetectBaud every chip shares.
//
// Only the build of a program that calls Uart.Close or Uart.DetectBaud has this file: the code generators add it to the
// code of such a program (ChipSharp.Abstractions' UartControlRuntime). Each chip's UART file compiles its
// ChipSharp_Runtime_UartClose and ChipSharp_Runtime_UartDetectBaud only when it is there:
//
//   #if __has_include("chipsharp_uart_control.h")
//   #include "chipsharp_uart_control.h"
//   void ChipSharp_Runtime_UartClose(chipsharp_i32 port) { ... }
//   chipsharp_i32 ChipSharp_Runtime_UartDetectBaud(chipsharp_i32 port, chipsharp_i32 timeout) { ... }
//   #endif
//
// So the build of a program without them has no such file: its runtime is compiled exactly as it always was, and the
// program is the same, byte for byte.
//
// What DetectBaud shares. A chip whose UART has no autobaud hardware times the character's edges itself: it waits for
// the RX line to be high, then low (the start bit's fall, the first edge, time 0), each look with its interrupts off so
// that the fall it sees comes with a count read just before (a look after an interrupt's handler is not near the fall:
// it waits for the next character then); from the fall on, interrupts off, it reads its counter and the line in a loop
// and keeps each change's count, since the fall, in times[] (at most CHIPSHARP_UART_EDGES: the fall and the nine bit
// boundaries after). The character's edges are at whole bits from the fall, up to the ninth bit (the stop bit's rise
// when the highest bit is 0): with w the shortest time between two edges so far (a bit, once a lone bit has passed),
// an edge 8.5 w or more after the fall is the character's last (chipsharp_uart_last), and one 9.5 w or more after it is
// the next character's, not this one's (chipsharp_uart_past), so the loop stops there, or at 9.5 w with no edge (the
// line high to the stop bit), or after CHIPSHARP_UART_SLOWEST of no edge at all (the line held low: no character).
// Then chipsharp_uart_bits finds the bit time, which the chip sets the port to at once, its interrupts still off; and
// chipsharp_uart_baud and chipsharp_uart_standard the speed DetectBaud returns.

#ifndef CHIPSHARP_UART_CONTROL_H
#define CHIPSHARP_UART_CONTROL_H

// The edges of a character a chip keeps: the start bit's fall and the nine bit boundaries after.
#define CHIPSHARP_UART_EDGES 10

// The slowest speed DetectBaud finds: a character's longest run of one level (the start bit and eight 0 bits) is then
// 30 ms.
#define CHIPSHARP_UART_SLOWEST_BAUD 300u

// An edge at t ticks from the fall, w the shortest time between two edges: the character's last possible one (the
// ninth bit, rounded: 8.5 w or more), or past the character (9.5 w or more: the next one's start bit).
#define chipsharp_uart_last(t, w) (2u * (t) >= 17u * (w))
#define chipsharp_uart_past(t, w) (2u * (t) >= 19u * (w))

// The bit time of the character whose edges came times[0..count-1] ticks after its fall (times[0] is 0): *span ticks
// make the bits it returns. Each edge's bit is found from the ones before it, starting with the shortest time between
// two edges as one bit, each closer than the one before; an edge more than a quarter of a bit away from a whole bit, or
// one past the ninth, does not make a character: 0. The span is from the first edge after the fall to the last (the
// fall's own count is the least sure: it was seen at the end of a look), or the fall's to the first's when there are
// only those.
static chipsharp_u8 chipsharp_uart_bits(const chipsharp_u32 *times, chipsharp_u8 count, chipsharp_u32 *span)
{
    if (count < 2)
    {
        return 0;
    }

    chipsharp_u32 shortest = times[1];
    for (chipsharp_u8 i = 2; i < count; i++)
    {
        chipsharp_u32 between = times[i] - times[i - 1];
        if (between < shortest)
        {
            shortest = between;
        }
    }

    if (shortest == 0)
    {
        return 0;
    }

    chipsharp_u32 first = (times[1] + shortest / 2u) / shortest; // the first edge's bit
    chipsharp_u32 bits = first;
    chipsharp_u32 ticks = times[1];
    for (chipsharp_u8 i = 2; i < count; i++)
    {
        chipsharp_u32 scaled = times[i] * bits; // the edge's time in bits, times ticks
        chipsharp_u32 bit = (scaled + ticks / 2u) / ticks;
        chipsharp_u32 whole = bit * ticks;
        chipsharp_u32 off = scaled > whole ? scaled - whole : whole - scaled;
        if (bit <= bits || 4u * off > ticks)
        {
            return 0;
        }

        bits = bit;
        ticks = times[i];
    }

    if (first == 0 || bits > 9u)
    {
        return 0;
    }

    if (count == 2)
    {
        *span = times[1];
        return (chipsharp_u8)first;
    }

    *span = times[count - 1] - times[1];
    return (chipsharp_u8)(bits - first);
}

// The speed of bits bits in span ticks of a counter of hz ticks a second, in baud, rounded.
static chipsharp_u32 chipsharp_uart_baud(chipsharp_u32 span, chipsharp_u8 bits, chipsharp_u32 hz)
{
    return span == 0 ? 0 : (hz * bits + span / 2u) / span;
}

// The one of the speeds rate and best nearer measured.
static chipsharp_u32 chipsharp_uart_nearer(chipsharp_u32 measured, chipsharp_u32 best, chipsharp_u32 rate)
{
    chipsharp_u32 off = measured > rate ? measured - rate : rate - measured;
    chipsharp_u32 best_off = measured > best ? measured - best : best - measured;
    return off < best_off ? rate : best;
}

// The standard speed nearest measured when it is within 3 percent of it, else measured itself. The standard speeds:
// 300 to 76800 doubling (300, 600, 1200, 2400, 4800, 9600, 19200, 38400, 76800), 14400 to 921600 doubling (14400,
// 28800, 57600, 115200, 230400, 460800, 921600), MIDI's 31250 and 8 to 64 times it (250000, 500000, 1000000, 2000000),
// and 74880 (the ESP8266's boot ROM's).
static chipsharp_i32 chipsharp_uart_standard(chipsharp_u32 measured)
{
    chipsharp_u32 best = 74880u;
    for (chipsharp_u32 rate = 300u; rate <= 76800u; rate <<= 1)
    {
        best = chipsharp_uart_nearer(measured, best, rate);
    }

    for (chipsharp_u32 rate = 14400u; rate <= 921600u; rate <<= 1)
    {
        best = chipsharp_uart_nearer(measured, best, rate);
    }

    best = chipsharp_uart_nearer(measured, best, 31250u);
    for (chipsharp_u32 rate = 250000u; rate <= 2000000u; rate <<= 1)
    {
        best = chipsharp_uart_nearer(measured, best, rate);
    }

    chipsharp_u32 off = measured > best ? measured - best : best - measured;
    return (chipsharp_i32)(off <= best && 100u * off <= 3u * best ? best : measured);
}

#endif
