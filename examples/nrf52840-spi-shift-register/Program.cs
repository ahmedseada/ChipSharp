// Counts from 0 to 9 on a 7-segment digit, over and over, one number every half second, through a 74HC595 shift
// register on the nRF52840 SuperMini's SPI (SPIM2): three pins drive the eight segments, and a second 74HC595 chained
// after the first would drive eight more on the same three. It prints each number on the console too (UARTE0, P0.06 at
// 115200 baud, through a USB-UART adapter), with no heap:
//
//   digit 0
//   digit 1
//   ...
//
// Wiring (the board's pins, the Pro Micro's names in brackets; three pins side by side on the board's edge): the
// 74HC595's DS (serial data, pin 14) to P1.15 (D18, A0), SPIM2's MOSI; SHCP (shift clock, pin 11) to P1.13 (D15),
// SPIM2's SCK; STCP (latch, pin 12) to P1.11 (D14), a plain pin here; OE (pin 13) to GND; MR (pin 10) and VCC (pin 16)
// to VCC (3.3 V); GND (pin 8) to GND. Its outputs Q0 to Q6 drive the segments A to G, and Q7 the decimal point, each
// through a 220 ohm resistor; the display's COM to GND (common cathode).
//
// SPI sends a byte most significant bit first, so after one byte the shift register's output Qn holds bit n: the same
// table of segments as when each segment has a pin of its own (bit 0 = A). The latch is the shift register's own chip
// select: its outputs show the new byte when it goes high, so the digit never flickers through the bits on their way.
// No pin reads anything back, so Spi.Open gets no RX pin (-1).
//
// It is examples\pico-spi-shift-register with the SuperMini's pins: the portable API alone.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Nrf52840SpiShiftRegister.dll -t nrf52840-supermini
// Flash:     chipsharp flash bin\Release\net10.0\Nrf52840SpiShiftRegister.dll -t nrf52840-supermini (see README.md)

using System;
using ChipSharp.Hardware;

const int Bus = 0;      // SPIM2: SCK P1.13, MOSI P1.15
const int Latch = 43;   // P1.11: the 74HC595's STCP

Spi.Open(Bus, sck: 45, tx: 47, rx: -1, frequency: 1_000_000, mode: 0);
Pin.Output(Latch);

for (var number = 0; ; number = (number + 1) % 10)
{
    Spi.WriteByte(Bus, Digits[number]);   // into the shift register, bit by bit
    Pin.Write(Latch, true);               // onto its outputs, all at once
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
