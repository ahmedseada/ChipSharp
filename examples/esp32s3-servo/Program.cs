// A servo sweeps on an ESP32-S3-DevKitC-1: its arm turns from 0 to 180 degrees and back, two degrees a step, over and
// over. A hobby servo reads the length of a pulse that comes 50 times a second: 1 ms turns it to one end (0 degrees),
// 2 ms to the other (180 degrees), 1.5 ms to the middle. The program makes the pulses on GPIO 6 (Pwm.Output at 50 Hz,
// Pwm.PulseMicroseconds for the length): the chip's LEDC makes them on its own (a low-speed timer from the 40 MHz
// crystal at 13 bits, a step of 2.44 us), so the program only says how long. Each 30 degrees go to the console (both
// Micro-USB ports: "USB", the chip's USB Serial/JTAG, and "UART", UART0 at 115200 baud) with the pulse's length.
//
// Wiring on the ESP32-S3-DevKitC-1 (pins labelled by their GPIO number):
//   the servo's signal (orange) to 6, its + (red) to 5V, its - (brown) to GND
// GPIO 6 is a plain pin (not a strapping pin, USB, UART0, the module's flash or PSRAM, JTAG or the RGB LED), the one
// the ESP32-C5's servo uses, which the LEDC reaches through the GPIO matrix. A real servo may draw more current than a
// USB port gives while it moves: power it from its own 5 V then, its - to the board's GND too (its signal takes the
// S3's 3.3 V levels).
//
// It is examples\esp32c5-servo as it is, pin and all, but for this comment: the portable API alone, so the same C#
// builds for the Pico too (change the pin number and -t pico).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32s3Servo.dll -t esp32s3-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32s3Servo.dll -t esp32s3-devkitc (see README.md)
// Simulate:  chipsim esp32s3 chipsharp-output\esp32s3-devkitc\Esp32s3Servo.rom.bin --ms 3800

using System;
using ChipSharp.Hardware;

const int Servo = 6;     // GPIO 6

Pwm.Output(Servo, 50);   // 50 pulses a second, 20 ms apart
var angle = 0;
var step = 2;
while (true)
{
    var pulse = 1000 + angle * 1000 / 180;         // 1000 to 2000 microseconds
    Pwm.PulseMicroseconds(Servo, pulse);
    if (angle % 30 == 0)
    {
        Console.WriteLine($"servo at {angle} degrees: pulse {pulse} us");
    }

    Timing.DelayMilliseconds(20);                  // one pulse at each angle
    angle += step;
    if (angle == 180 || angle == 0)
    {
        step = -step;
    }
}
