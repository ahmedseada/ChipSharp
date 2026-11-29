// A servo sweeps on an ESP32-DevKitC: its arm turns from 0 to 180 degrees and back, two degrees every 20 ms, over and
// over. A hobby servo reads the length of a pulse that comes 50 times a second: 1 ms turns it to one end (0 degrees),
// 2 ms to the other (180 degrees), 1.5 ms to the middle. The program makes the pulses on GPIO 18 (Pwm.Output at 50 Hz,
// Pwm.PulseMicroseconds for the length): the chip's LEDC makes them on its own (a high-speed timer at 16 bits, a step of
// 0.305 us), so the program only says how long. Each 30 degrees go to the console (UART0, the board's USB port, 115200
// baud) with the pulse's length.
//
// Wiring on the ESP32-DevKitC (pins labelled by their GPIO number):
//   the servo's signal (orange) to 18, its + (red) to 5V, its - (brown) to GND
// GPIO 18 is a plain digital pad, not a strapping pin, the module's flash, the console's or JTAG's, and the LEDC reaches
// it through the GPIO matrix. A real servo may draw more current than a USB port gives while it moves: power it from its
// own 5 V then, its - to the board's GND too (its signal takes the ESP32's 3.3 V levels).
//
// It is examples\esp32c5-servo with the pin changed: the portable API alone, so the same C# builds for the Pico (change
// the pin number and -t pico). On the ESP32 a step takes two PWM periods, 40 ms, not the C5's 20: Pwm.PulseMicroseconds
// waits until the duty before is taken (the LEDC clears DUTY_START a period or two after it is set: ESP-IDF's rule for
// the ESP32), and the 20 ms delay comes on top, so a sweep to 180 and back takes 7.2 s.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32Servo.dll -t esp32-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32Servo.dll -t esp32-devkitc (see README.md)
// Simulate:  chipsim esp32 chipsharp-output\esp32-devkitc\Esp32Servo.rom.bin --ms 7600

using System;
using ChipSharp.Hardware;

const int Servo = 18;    // GPIO 18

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
