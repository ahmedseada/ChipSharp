// Fades an LED on WCH's CH32V003 evaluation board's PD4 up and down, forever: a PWM output at 1 kHz whose pulse grows
// from 0 to the whole period in a second, then shrinks back in another.
//
// Pwm.Output makes PD4 a PWM output (TIM2's channel 1 on the CH32V003; PD3 and PC0 are its channels 2 and 3, at the
// same frequency), at the nearest frequency the timer makes to the one asked for: 1000 Hz exactly, a period of
// 1000 us. The chip then switches the pin itself; Pwm.PulseMicroseconds sets how long it is high in each period, which
// the eye sees as the LED's brightness.
//
// It is examples/stm8-pwm-fade, line for line: the two chips share a pinout, and PD4 is TIM2's channel 1 on both. The
// same C# builds for "pico" (any GPIO), "uno" (D9) or a Padauk board ("pfs154-bare", PA3) with another pin number.
//
// Wiring: an LED with a 220 ohm resistor from PD4 (pin 28 by ChipSharp's numbers, port * 8 + bit) to GND: it lights
// while PD4 is high. Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Ch32v003PwmFade.dll -t ch32v003-evt
// Flash:     chipsharp flash bin\Release\net10.0\Ch32v003PwmFade.dll -t ch32v003-evt (see README.md)
// Simulate:  chipsim ch32v003 chipsharp-output\ch32v003-evt\Ch32v003PwmFade.bin --ms 2100

using ChipSharp.Hardware;

const int Led = 28;                 // PD4
const int Frequency = 1000;         // Hz: a period of 1000 us
const int Step = 20;                // us more, or less, every 20 ms: 50 steps a second

Pwm.Output(Led, Frequency);
while (true)
{
    for (int pulse = 0; pulse < 1000; pulse += Step)    // brighter
    {
        Pwm.PulseMicroseconds(Led, pulse);
        Timing.DelayMilliseconds(20);
    }

    for (int pulse = 1000; pulse > 0; pulse -= Step)    // and dimmer
    {
        Pwm.PulseMicroseconds(Led, pulse);
        Timing.DelayMilliseconds(20);
    }
}
