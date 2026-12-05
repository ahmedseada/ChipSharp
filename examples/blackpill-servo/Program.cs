// A servo sweeps on a Black Pill: its arm turns from 0 to 180 degrees and back, two degrees every 20 ms, over and over.
// A hobby servo reads the length of a pulse that comes 50 times a second: 1 ms turns it to one end (0 degrees), 2 ms
// to the other (180 degrees), 1.5 ms to the middle. The program makes the pulses on PA8 (Pwm.Output at 50 Hz,
// Pwm.PulseMicroseconds for the length): TIM1 makes them on its own (96 MHz / 30, 64000 counts a period, a step of
// 0.31 us), so the program only says how long. Each 30 degrees go to the console (USART1, PA9 at 115200 baud, through a
// USB-UART adapter) with the pulse's length.
//
// Wiring (the board's labels):
//   the servo's signal (orange) to A8, its + (red) to 5V, its - (brown) to GND
// PA8 is 5 V tolerant (DS10314 Table 8's FT) and takes the servo's 3.3 V signal as it is. A real servo may draw more
// current than a USB port gives while it moves: power it from its own 5 V then, its - to the board's GND too.
//
// It is examples\bluepill-servo on the STM32F411CE: the same pin, the same program.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\BlackPillServo.dll -t blackpill-f411
// Flash:     chipsharp flash bin\Release\net10.0\BlackPillServo.dll -t blackpill-f411 (see README.md)

using System;
using ChipSharp.Hardware;

const int Servo = 8;     // PA8: TIM1's channel 1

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
