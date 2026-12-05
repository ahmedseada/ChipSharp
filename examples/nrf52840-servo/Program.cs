// A servo sweeps on an nRF52840 SuperMini: its arm turns from 0 to 180 degrees and back, two degrees every 20 ms, over
// and over. A hobby servo reads the length of a pulse that comes 50 times a second: 1 ms turns it to one end
// (0 degrees), 2 ms to the other (180 degrees), 1.5 ms to the middle. The program makes the pulses on P0.24
// (Pwm.Output at 50 Hz, Pwm.PulseMicroseconds for the length): the chip's PWM0 makes them on its own (16 MHz / 16,
// 20000 counts of 1 us a period), so the program only says how long. Each 30 degrees go to the console (UARTE0, P0.06
// at 115200 baud, through a USB-UART adapter) with the pulse's length.
//
// Wiring (the board's pins, the Pro Micro's names in brackets):
//   the servo's signal (orange) to P0.24 (D5), its + (red) to the board's B+/RAW or a 5 V supply, its - (brown) to GND
// Most servos take the 3.3 V signal as it is. A real servo may draw more current than a USB port gives while it moves:
// power it from its own 5 V then, its - to the board's GND too.
//
// It is examples\bluepill-servo with the pin changed: the portable API alone.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Nrf52840Servo.dll -t nrf52840-supermini
// Flash:     chipsharp flash bin\Release\net10.0\Nrf52840Servo.dll -t nrf52840-supermini (see README.md)

using System;
using ChipSharp.Hardware;

const int Servo = 24;    // P0.24: a channel of PWM0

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
