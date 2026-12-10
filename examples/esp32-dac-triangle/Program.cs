// A triangle wave on an ESP32-DevKitC's DAC1, GPIO 25: the voltage climbs from 0 V to 3.3 V in 255 steps of 2 ms, then
// falls back the same way, over and over, a cycle each 1.02 s. The DAC holds each step on its own (Dac.Write: 0 to
// 255, 3.3 V * step / 255); the program only says when to take the next. The console (UART0, the board's USB port,
// 115200 baud) counts the cycles.
//
// Wiring on the ESP32-DevKitC (pins labelled by their GPIO number):
//   GPIO 25 to a voltmeter's or an oscilloscope's input, its ground to GND; or an LED (from 25, through 330 ohm, to GND),
//   which lights in the upper part of each ramp
// GPIO 25 is the ESP32's DAC1 (GPIO 26 is DAC2): the only pins with a DAC. Dac.Output starts the pin at 0 V; nothing
// else may drive it meanwhile.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32DacTriangle.dll -t esp32-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32DacTriangle.dll -t esp32-devkitc (see README.md)
// Simulate:  chipsim esp32 chipsharp-output\esp32-devkitc\Esp32DacTriangle.rom.bin --ms 2100

using System;
using ChipSharp.Hardware;

const int Out = 25;              // GPIO 25, DAC1
const int Highest = 255;         // the ESP32's DAC: 8 bits

Dac.Output(Out);                 // 0 V
Console.WriteLine("a triangle on GPIO 25: 0 V to 3.3 V and back, 2 ms a step");
var cycles = 0;
while (true)
{
    for (var step = 1; step <= Highest; step++)        // up: 0 V to 3.3 V
    {
        Dac.Write(Out, step);
        Timing.DelayMilliseconds(2);
    }

    for (var step = Highest - 1; step >= 0; step--)    // down: back to 0 V
    {
        Dac.Write(Out, step);
        Timing.DelayMilliseconds(2);
    }

    cycles++;
    Console.WriteLine($"cycle {cycles}");
}
