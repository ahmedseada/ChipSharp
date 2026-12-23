// Counts from 0 to 9 on a 7-segment digit, over and over, one number every half second, through a 74HC595 shift
// register on the WEMOS D1 Mini's SPI: three pins drive the eight segments, and a second 74HC595 chained after the first
// would drive eight more on the same three. It prints each number on the console too (UART0, the board's CH340, 115200
// baud):
//
//   digit 0
//   digit 1
//   ...
//
// Wiring on the D1 Mini (the board's labels):
//   the 74HC595's DS (serial data, its pin 14) to D7 (GPIO13, the usual MOSI); SHCP (shift clock, pin 11) to D5
//   (GPIO14, the usual SCK); STCP (latch, pin 12) to D6 (GPIO12, the usual MISO, free as nothing is read back); OE
//   (pin 13) to G, MR (pin 10) and VCC (pin 16) to 3V3, GND (pin 8) to G. Its outputs Q0 to Q6 drive the segments A to
//   G, and Q7 the decimal point, each through a 220 ohm resistor; the display's COM to G (common cathode).
// None of the three is a strapping pin (D3, D4, D8) or the console's (TX, RX).
//
// The ESP8266 has no SPI controller a program can use, so the runtime drives the bus in software on any pins, up to
// 2 MHz. SPI sends a byte most significant bit first, so after one byte the shift register's output Qn holds bit n: the
// same table of segments as when each segment has a pin of its own (bit 0 = A). The latch is the shift register's own
// chip select: its outputs show the new byte when it goes high, so the digit never flickers through the bits on their
// way. No pin reads anything back, so Spi.Open gets no RX pin (-1).
//
// It is examples\pico-spi-shift-register with the D1 Mini's pins: the portable API alone.
//
// Not yet tried on a real board: built and run in ChipSharp's simulator only (see README.md).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\D1MiniSpiShiftRegister.dll -t d1-mini
// Flash:     chipsharp flash bin\Release\net10.0\D1MiniSpiShiftRegister.dll -t d1-mini (see README.md)
// Simulate (the three pins' highs and lows and the console: chipsim's 74HC595 plugs into a chip's SPI controller, and the
// ESP8266's bus is software on three pins):
//   chipsim esp8266 chipsharp-output\d1-mini\D1MiniSpiShiftRegister.bin --ms 1100

using System;
using ChipSharp.Hardware;

const int Bus = 0;       // the ESP8266's one SPI bus (in software)
const int Latch = 12;    // D6

Spi.Open(Bus, sck: 14, tx: 13, rx: -1, frequency: 1_000_000, mode: 0);   // SCK D5, MOSI D7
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
