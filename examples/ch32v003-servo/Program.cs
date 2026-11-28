// A servo sweeps from 0 to 180 degrees and back, over and over, on WCH's CH32V003 evaluation board. A hobby servo reads
// the length of a pulse that comes 50 times a second: 1 ms turns it to one end (0 degrees), 2 ms to the other (180
// degrees), 1.5 ms to the middle. Pwm.Output makes the 50 Hz, Pwm.PulseMicroseconds the length; the chip makes the
// pulses on its own (TIM1, in counts of 0.3125 us at 50 Hz: 1 ms, 1.5 ms and 2 ms exactly, the others to the nearest
// count), and the program only says where to go. Each 45 degrees goes to the console (USART1: PD5 sends, 115200 baud; a
// WCH-LinkE's RX on PD5).
//
// It is examples/pico-servo with the board's pin: PC4, TIM1's channel 4. The other pins PWM has are TIM1's PD2 and PC3
// and TIM2's PD4, PD3 and PC0; each timer runs at one frequency, its channels'.
//
// Wiring (README.md has it pin by pin): the servo's signal to PC4, its + to 5 V and its - to GND. The chip's 3.3 V
// pulse is enough for a servo's signal. A servo that moves draws more current than a WCH-LinkE gives: power it from a
// 5 V supply of its own then, its - to the board's GND too. No heap: numbers, and text printed straight away.
//
// Build it with ChipSharp for the target "ch32v003-evt", then flash the .bin through a WCH-LinkE (see README.md):
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Ch32v003Servo.dll -t ch32v003-evt
//   chipsharp flash bin\Release\net10.0\Ch32v003Servo.dll -t ch32v003-evt
// Simulate (the PWM's periods on PC4, and the console):
//   chipsim ch32v003 chipsharp-output\ch32v003-evt\Ch32v003Servo.bin --ms 3000

using System;
using ChipSharp.Hardware;

const int Servo = 20;   // PC4, TIM1's channel 4

Pwm.Output(Servo, 50);  // 50 pulses a second, 20 ms apart
while (true)
{
    for (var angle = 0; angle <= 180; angle += 5)
    {
        Turn(angle);
    }

    for (var angle = 175; angle > 0; angle -= 5)
    {
        Turn(angle);
    }
}

static void Turn(int angle)
{
    Pwm.PulseMicroseconds(Servo, 1000 + angle * 1000 / 180);
    if (angle % 45 == 0)
    {
        Console.WriteLine($"servo at {angle} degrees");
    }

    Timing.DelayMilliseconds(40); // two pulses at each angle: time for the servo to get there
}
