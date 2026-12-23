// Counts from 0 to 9 on a 7-segment digit, over and over, one number every half second, through a 74HC595 shift
// register: three pins drive the eight segments, and a second 74HC595 chained after the first would drive eight more on
// the same three. That is the trick for a chip with five pins.
// Not yet tried on a real chip. Not yet tried on a real board.
//
// The ATtiny85 has no SPI controller: ChipSharp's Spi drives the bus with the chip's USI in its three-wire mode, as
// Atmel's AVR319 does: the clock on PB2 (USCK) and the data on PB1 (DO). The latch is PB0: the USI's DI, which
// Spi.Open takes as its RX pin (the USI's pins are fixed), but nothing is read back here, so Pin.Output makes PB0 a
// plain output after it, and the USI only reads the latch's level. All three are free on the Digispark too (P0, P1,
// P2), so the same program builds for both targets: "attiny85", the chip on its own at 8 MHz, and "digispark" at
// 16.5 MHz. On the Digispark, PB1 is also its LED (P1), which flickers with the data. The program writes nothing to the
// console: on the Digispark the console's pin is P0, the latch.
//
// Wiring: the 74HC595's DS (serial data) to PB1, SHCP (shift clock) to PB2, STCP (latch) to PB0; OE to GND, MR and
// VCC to 5V, GND to GND. Its outputs Q0 to Q6 drive the segments A to G, and Q7 the decimal point, each through a
// 220 ohm resistor; the display's COM to GND (common cathode).
//
// SPI sends a byte most significant bit first, so after one byte the shift register's output Qn holds bit n: the same
// table of segments as when each segment has a pin of its own (bit 0 = A). The latch is the shift register's own chip
// select: its outputs show the new byte when it goes high, so the digit never flickers through the bits on their way.
// It is examples/pico-spi-shift-register on the ATtiny85's pins. Build and flash it as examples/attiny85-blink (or
// examples/digispark-blink) says, with Attiny85SpiShiftRegister.dll; simulate it with a simulated 74HC595, its latch on
// PB0 (on the Digispark, --console none: the simulator reads no console on P0, the latch):
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\attiny85\Attiny85SpiShiftRegister.hex --chip attiny85 --ms 1600 --spi 0=74hc595@PB0
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\digispark\Attiny85SpiShiftRegister.hex --chip attiny85 --board digispark --console none --ms 1600 --spi 0=74hc595@PB0

using System;
using ChipSharp.Hardware;

const int Bus = 0;                  // the USI: USCK PB2, DO PB1
const int Latch = 0;                // PB0

Spi.Open(Bus, sck: 2, tx: 1, rx: 0, frequency: 250_000, mode: 0);
Pin.Output(Latch);           // after Spi.Open, which makes PB0 an input

for (var number = 0; ; number = (number + 1) % 10)
{
    Spi.WriteByte(Bus, Digits[number]);   // into the shift register, bit by bit
    Pin.Write(Latch, true);         // onto its outputs, all at once
    Pin.Write(Latch, false);
    Timing.DelayMilliseconds(500);
}

partial class Program
{
    // the segments' bits: A the top, B and C down the right, D the bottom, E and F up the left, G the middle
    // (bit 7, the decimal point, off)
    const int A = 1 << 0, B = 1 << 1, C = 1 << 2, D = 1 << 3, E = 1 << 4, F = 1 << 5, G = 1 << 6;

    // The segments each digit lights, 0 to 9. In flash.
    static ReadOnlySpan<byte> Digits => new byte[]
    {
        A | B | C | D | E | F, B | C, A | B | D | E | G, A | B | C | D | G, B | C | F | G, A | C | D | F | G,
        A | C | D | E | F | G, A | B | C, A | B | C | D | E | F | G, A | B | C | D | F | G,
    };
}
