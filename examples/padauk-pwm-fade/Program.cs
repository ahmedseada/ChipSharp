// Fades an LED on a Padauk chip's PA3 up and down, forever: a PWM output at 1 kHz whose pulse grows from 0 to the
// whole period in a second, then shrinks back in another.
//
// Pwm.Output makes PA3 a PWM output (TM2's), at the nearest frequency the timer makes to the one asked for: 1008 Hz for
// 1000, a period of 992 us. PA3 is the one PWM pin that every Padauk chip ChipSharp has, in every package: the PMS152
// has no TM3, whose pins are PB5, PB6 and PB7. TM2 also runs the timer event (Timing.Every...), so a program has one or
// the other: this one waits with delays. The chip then switches the pin itself; Pwm.PulseMicroseconds sets how long it
// is high in each period, which the eye sees as the LED's brightness. (Pwm.Duty, the duty cycle as a double from 0 to
// 1, needs a 64-bit double, which SDCC does not have: chipsharp check says so; the pulse in microseconds works
// everywhere.)
//
// One variable and two do-while loops, not two for loops each with a variable of its own: in the C that SDCC compiles,
// that takes 6 bytes less of RAM, and so the fade fits the PMS171B's 96 bytes beside the 48 kept for the stack.
//
// Wiring: an LED with its resistor from PA3 (pin 3 by ChipSharp's numbers) to GND. Build and flash it as
// examples/padauk-blink says, with PadaukPwmFade.dll and the chip's board (-t pfs154-bare, -t pms171b-bare, ...);
// chipsim prints each new period of PA3:
//   chipsim pfs154 chipsharp-output\pfs154-bare\PadaukPwmFade.hex --ms 2100
// It does not fit the PMS152's 80 bytes of RAM (README.md has each chip's sizes). The same C# builds for "pico" (any
// GPIO) or "uno" (D9) with another pin number.

using ChipSharp.Hardware;

const int Led = 3;                  // PA3
const int Frequency = 1000;         // Hz: a period of about 1000 us
const int Step = 20;                // us more, or less, every 20 ms: 50 steps a second

Pwm.Output(Led, Frequency);
int pulse = 0;
while (true)
{
    do                              // brighter: 0, 20, ... 980 us
    {
        Pwm.PulseMicroseconds(Led, pulse);
        Timing.DelayMilliseconds(20);
        pulse += Step;
    }
    while (pulse < 1000);

    do                              // and dimmer: 1000 (the whole period), 980, ... 20 us
    {
        Pwm.PulseMicroseconds(Led, pulse);
        Timing.DelayMilliseconds(20);
        pulse -= Step;
    }
    while (pulse > 0);
}
