// Counts from 0 to 9 on a 7-segment digit on the ESP32-C5-DevKitC-1, over and over, one number every half second,
// through a 74HC595 shift register on SPI: three pins drive the eight segments, and a second 74HC595 chained after the
// first would drive eight more on the same three. It prints each number on the console too (the USB Serial/JTAG port,
// the board's USB-C port marked USB), with no heap:
//
//   digit 0
//   digit 1
//   ...
//
// Wiring (the board's labels; diagram.json has it for Wokwi): the 74HC595's DS (serial data) to 9, SPI's TX; SHCP
// (shift clock) to 8, SPI's SCK; STCP (latch) to 10, a plain pin; OE to GND, MR and VCC to 3V3, GND to GND. Its outputs
// Q0 to Q6 drive the segments A to G, and Q7 the decimal point, each through a 220 ohm resistor; the display's COM to
// GND (common cathode). GPIO 8, 9 and 10 are plain pins, side by side on the ESP32-C5 Mini's header too: the same
// program builds for it with -t esp32c5-mini. Not yet tried on a real board.
//
// SPI sends a byte most significant bit first, so after one byte the shift register's output Qn holds bit n: the same
// table of segments as when each segment has a pin of its own (bit 0 = A). The latch is the shift register's own chip
// select: its outputs show the new byte when it goes high, so the digit never flickers through the bits on their way.
// No pin reads anything back, so Spi.Open gets no RX pin (-1). It is examples\pico-spi-shift-register with this
// board's pins.
//
// Build it with ChipSharp for the target "esp32c5-devkitc" (or "esp32c5-mini"), then flash it (see the README):
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Esp32c5SpiShiftRegister.dll -t esp32c5-devkitc
//   chipsharp flash bin\Release\net10.0\Esp32c5SpiShiftRegister.dll -t esp32c5-devkitc
// and run it in chipsim with a simulated 74HC595, its latch on GPIO 10:
//   chipsim esp32c5 chipsharp-output\esp32c5-devkitc\Esp32c5SpiShiftRegister.rom.bin --spi 0=74hc595@GPIO10 --ms 2000

using System;
using ChipSharp.Hardware;

const int Bus = 0;
const int Latch = 10;

Spi.Open(Bus, sck: 8, tx: 9, rx: -1, frequency: 1_000_000, mode: 0);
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
