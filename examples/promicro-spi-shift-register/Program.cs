// Counts from 0 to 9 on a 7-segment digit, over and over, one number every half second, through a 74HC595 shift
// register on the Pro Micro's SPI bus: three pins drive the eight segments, and a second 74HC595 chained after the
// first would drive eight more on the same three. Not yet tried on a real board. It prints each number on the USB
// console too (dropped until a terminal opens the port, as the Leonardo's Serial drops it):
//
//   digit 0
//   digit 1
//   ...
//
// Wiring: the 74HC595's DS (serial data) to D16, SPI's MOSI; SHCP (shift clock) to D15, SPI's SCK; STCP (latch) to D10,
// a plain pin; OE to GND, MR and VCC to VCC (5 V on the 5 V Pro Micro), GND to GND. Its outputs Q0 to Q6 drive the
// segments A to G, and Q7 the decimal point, each through a 220 ohm resistor; the display's COM to GND (common
// cathode).
//
// SPI sends a byte most significant bit first, so after one byte the shift register's output Qn holds bit n: the same
// table of segments as when each segment has a pin of its own (bit 0 = A). The latch is the shift register's own chip
// select: its outputs show the new byte when it goes high, so the digit never flickers through the bits on their way.
// No pin reads anything back, so Spi.Open gets no RX pin (-1). Spi.Open also makes PB0, SPI's SS and the RX LED, an
// output, high (the LED off), which keeps the chip the bus's controller. It is examples/pico-spi-shift-register on the
// Pro Micro's pins.
//
// Build and flash it as examples/promicro-blink says, with ProMicroSpiShiftRegister.dll; simulate it with a simulated
// 74HC595, its latch on D10:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\promicro\ProMicroSpiShiftRegister.hex --chip atmega32u4 --ms 1600 --spi 0=74hc595@D10

using System;
using ChipSharp.Hardware;

const int Bus = 0;
const int Latch = 10;               // D10 (PB6)

Spi.Open(Bus, sck: 15, tx: 16, rx: -1, frequency: 1_000_000, mode: 0);
Pin.Output(Latch);

for (var number = 0; ; number = (number + 1) % 10)
{
    Spi.WriteByte(Bus, Digits[number]);   // into the shift register, bit by bit
    Pin.Write(Latch, true);         // onto its outputs, all at once
    Pin.Write(Latch, false);
    Console.WriteLine($"digit {number}");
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
