// Counts from 0 to 9 on a 7-segment digit, over and over, one number every half second, through a 74HC595 shift
// register on the CH32V003's SPI1: three pins drive the eight segments, and a second 74HC595 chained after the first
// would drive eight more on the same three. That is the trick for a chip with few pins. It prints each number on
// USART1 (PD5, 115200 baud) too, with no heap:
//
//   digit 0
//   digit 1
//   ...
//
// Wiring: the 74HC595's DS (serial data) to PC6, SPI1's MOSI; SHCP (shift clock) to PC5, SPI1's SCK; STCP (latch) to
// PC4, a plain pin; OE to GND, MR and VCC to 3.3 V, GND to GND. Its outputs Q0 to Q6 drive the segments A to G, and Q7
// the decimal point, each through a 220 ohm resistor; the display's COM to GND (common cathode). It is
// examples\stm8-spi-shift-register on the same pins (the two chips share a pinout), and examples\pico-spi-shift-register
// with the CH32V003's.
//
// SPI sends a byte most significant bit first, so after one byte the shift register's output Qn holds bit n: the same
// table of segments as when each segment has a pin of its own (bit 0 = A). The latch is the shift register's own chip
// select: its outputs show the new byte when it goes high, so the digit never flickers through the bits on their way.
// No pin reads anything back, so Spi.Open gets no RX pin (-1), and PC7 stays free.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Ch32v003SpiShiftRegister.dll -t ch32v003-evt
// Flash:     chipsharp flash bin\Release\net10.0\Ch32v003SpiShiftRegister.dll -t ch32v003-evt (see README.md)
// Simulate:  chipsim ch32v003 chipsharp-output\ch32v003-evt\Ch32v003SpiShiftRegister.bin --ms 2000 --spi 0=74hc595@PC4

using System;
using ChipSharp.Hardware;

const int Bus = 0;                  // SPI1: SCK on PC5, MOSI on PC6, MISO on PC7
const int Sck = 21;                 // PC5 (port * 8 + bit)
const int Mosi = 22;                // PC6
const int Latch = 20;               // PC4

Spi.Open(Bus, sck: Sck, tx: Mosi, rx: -1, frequency: 1_000_000, mode: 0);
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
