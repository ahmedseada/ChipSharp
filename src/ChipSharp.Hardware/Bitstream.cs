namespace ChipSharp.Hardware;

/// <summary>
/// A bit stream: a pin the chip times itself, bit by bit, for parts that take their data as pulses on one wire, each bit
/// a high and then a low whose length says 0 or 1 (WS2812 and SK6812 LEDs and their kin, which their datasheets call
/// NRZ). <see cref="Open"/> sets the pin up with the times, in nanoseconds: every bit lasts <c>period</c>, high for
/// <c>zeroHigh</c> of it for a 0 and <c>oneHigh</c> for a 1; <see cref="Write"/> sends bytes, each from its most
/// significant bit, and returns once the line has been low for <c>reset</c> after the last:
/// <code>
/// Bitstream.Open(16, zeroHigh: 300, oneHigh: 625, period: 1250, reset: 300_000);   // a WS2812B-V5's times
/// Span&lt;byte&gt; grb = stackalloc byte[3];                                          // green, red, blue
/// grb[1] = 255;                                                                    // red
/// Bitstream.Write(16, grb);
/// </code>
/// ChipSharp.Components' <c>Ws2812Pin</c> does this for a chain of LEDs.
/// </summary>
/// <remarks>
/// <para>
/// C# cannot time a pin to a tenth of a microsecond; a chip with hardware that runs its own small program on a pin by
/// its own clock can, and so can a runtime's loop whose every instruction's cycles are counted (the AVRs', below). Such
/// a chip's target file says <c>"bitstream": true</c>, and <c>chipsharp check</c> refuses Bitstream on every other. Today the Raspberry Pi Pico's RP2040 and the RP2350
/// (RP2350-Zero) have it, through PIO: a state machine runs a program of four instructions (pico-sdk's ws2812.pio), its
/// clock divided from the chip's (125 or 150 MHz) so that each part of a bit is a whole number of its cycles. The times
/// are made as nearly as the chip's clock divides (the RP2040 to 8 ns, the RP2350 to 6.7 ns): the high of a 0, the rest
/// of the high of a 1 and the low after it are each 1 to 16 cycles of the state machine. Eight pins at once (two PIOs of
/// four state machines). The ESP32, ESP32-S3, C3, C5 and C6 have it through their RMT, a peripheral that sends a list of
/// highs and lows from its memory, each a whole number of its clock's ticks (25 ns of the 40 MHz crystal or APB; 20.8
/// ns of the C5's 48 MHz crystal): 8 pins at once on the ESP32, 4 on the S3, 2 on the C3, C5 and C6. The ATmega328P, the
/// ATmega32U4 and the ATtiny85 (the Uno, the Nano, the Pro Micro, the Digispark and the chips on their own) have no such
/// hardware, but a CPU whose every instruction takes a known number of cycles: their runtime sends the bits with a loop
/// counted in the clock's cycles, interrupts off, on any pin and any number of pins, at the times of a WS2812 and its
/// kin only (a 0's high, a 1's high and the bit each within 150 ns of a WS2812B-V5's or an earlier WS2812B's: 313, 625
/// and 1250 ns, or 375, 813 and 1250, at 16 MHz), at a clock of 8 MHz or more (the chip's file's "bitstream.clockHz",
/// which <c>chipsharp check</c> holds the board's clock to), from bytes in RAM.
/// </para>
/// <para>
/// The line rests low between writes. The chip times every bit itself. On the RP2040 and the RP2350 an interrupt during
/// <see cref="Write"/> does not change a bit; one longer than 8 bytes' bits (the chip's queue) only makes the low between
/// two bytes longer. On the ESP32s the RMT's memory is refilled as it sends, so interrupts wait while that goes on (about
/// 30 µs an LED; on the ESP32 only past what its memory holds at once, 21 LEDs on the first pin). On the AVRs interrupts
/// wait for the whole write, the same 30 µs an LED.
/// </para>
/// <para>
/// These methods run on a chip, in a program built with ChipSharp. On .NET itself they throw
/// <see cref="PlatformNotSupportedException"/>.
/// </para>
/// </remarks>
public static class Bitstream
{
    /// <summary>
    /// Makes <paramref name="pin"/> a bit stream output, low: each bit <paramref name="period"/> nanoseconds, high for
    /// <paramref name="zeroHigh"/> of them for a 0 and <paramref name="oneHigh"/> for a 1 (0 &lt; zeroHigh &lt; oneHigh
    /// &lt; period, up to 1 ms), and low for <paramref name="reset"/> nanoseconds after the last bit of each
    /// <see cref="Write"/>. The same pin and times again change nothing (but the reset). A pin or times the chip cannot
    /// make stop the program, saying why.
    /// </summary>
    public static void Open(int pin, int zeroHigh, int oneHigh, int period, int reset) => throw ChipOnly.Method("Bitstream.Open");

    /// <summary>
    /// Sends <paramref name="data"/> on <paramref name="pin"/>, which <see cref="Open"/> has set up, each byte from its
    /// most significant bit, and returns once the last bit has left and the line has been low for the reset time (at
    /// once for no bytes).
    /// </summary>
    public static void Write(int pin, ReadOnlySpan<byte> data) => throw ChipOnly.Method("Bitstream.Write");
}
