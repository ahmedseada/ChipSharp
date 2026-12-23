// Counts from 0 to 9 on a 7-segment digit, over and over, one number every half second, through a 74HC595 shift
// register on an ESP32-DevKitC's SPI: three pins drive the eight segments, and a second 74HC595 chained after the first
// would drive eight more on the same three. It prints each number on the console too (UART0, the board's USB port,
// 115200 baud), with no heap:
//
//   digit 0
//   digit 1
//   ...
//
// Wiring on the ESP32-DevKitC (pins labelled by their GPIO number; diagram.json has it for Wokwi):
//   the 74HC595's DS (serial data, its pin 14) to 23, SPI3's MOSI; SHCP (shift clock, pin 11) to 18, SPI3's SCK; STCP
//   (latch, pin 12) to 19, a plain pin; OE (pin 13) to GND, MR (pin 10) and VCC (pin 16) to 3V3, GND (pin 8) to GND.
//   Its outputs Q0 to Q6 drive the segments A to G, and Q7 the decimal point, each through a 220 ohm resistor; the
//   display's COM to GND (common cathode).
// 18 and 23 are SPI3's (VSPI's) own IO MUX pins, free on the DevKitC; 19, SPI3's MISO pin, is free as nothing is read
// back. None of them is a strapping pin, the module's flash, the console's or JTAG's.
//
// SPI sends a byte most significant bit first, so after one byte the shift register's output Qn holds bit n: the same
// table of segments as when each segment has a pin of its own (bit 0 = A). The latch is the shift register's own chip
// select: its outputs show the new byte when it goes high, so the digit never flickers through the bits on their way.
// No pin reads anything back, so Spi.Open gets no RX pin (-1).
//
// It is examples\pico-spi-shift-register with the ESP32's pins and bus (bus 1 is SPI3): the portable API alone.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32SpiShiftRegister.dll -t esp32-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32SpiShiftRegister.dll -t esp32-devkitc (see README.md)
// Simulate (a simulated 74HC595 on SPI3, its latch on GPIO 19):
//   chipsim esp32 chipsharp-output\esp32-devkitc\Esp32SpiShiftRegister.rom.bin --ms 2100 --spi 1=74hc595@GPIO19

using System;
using ChipSharp.Hardware;

const int Bus = 1;       // SPI3 (VSPI)
const int Latch = 19;

Spi.Open(Bus, sck: 18, tx: 23, rx: -1, frequency: 1_000_000, mode: 0);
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
