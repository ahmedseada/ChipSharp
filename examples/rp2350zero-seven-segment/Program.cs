// Counts from 0 to 9 on a 7-segment display, over and over, one digit a second, and prints each over the serial port
// (GPIO 0, 115200 baud), with no heap:
//
//   digit 0
//   digit 1
//   ...
//
// Wiring: segments A to G on GPIO 2 to GPIO 8, each through a 220 ohm resistor, and COM to GND (common cathode; for a
// common-anode display, COM to 3V3 and commonAnode: true), as examples\pico-seven-segment.
//
// SevenSegment comes from ChipSharp.Components, the drivers of parts connected to the chip: plain C# over Pin, which
// ChipSharp compiles with the program (what it calls of it). new SevenSegment makes the pins outputs and the display
// blank; Show lights the segments of a digit, from a table in flash. Build it with ChipSharp for the target
// "rp2350-zero":
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Rp2350ZeroSevenSegment.dll -t rp2350-zero
//     chipsharp flash bin\Release\net10.0\Rp2350ZeroSevenSegment.dll -t rp2350-zero   # BOOT held while plugging in

using System;
using ChipSharp.Components;
using ChipSharp.Hardware;

var display = new SevenSegment(firstPin: 2);     // A to G on GP2 to GP8, common cathode

for (var digit = 0; ; digit = (digit + 1) % 10)
{
    display.Show(digit);
    Console.WriteLine($"digit {digit}");
    Timing.DelayMilliseconds(1000);
}
