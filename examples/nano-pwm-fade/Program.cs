// Fades an LED on the Arduino Nano's D9 up and down, forever: a PWM output at 1 kHz whose pulse grows from 0 to the
// whole period in a second, then shrinks back in another. Not yet tried on a real board.
//
// Pwm.Output makes D9 a PWM output at 1000 Hz, a period of 1000 us: D9 is Timer1's, which makes any frequency from
// 1 Hz to 10 kHz, its edges to the half microsecond, as on the Uno. The chip then switches the pin itself;
// Pwm.PulseMicroseconds sets how long it is high in each period, which the eye sees as the LED's brightness. It is
// examples/uno-pwm-fade's program, line for line.
//
// Wiring: an LED from D9 through a 220 ohm resistor to GND (diagram.json has it for Wokwi, wired directly: Wokwi needs
// no resistors). Build it with ChipSharp for the target "nano", as examples/nano-blink says, with NanoPwmFade.dll;
// simulate it, which prints D9's pulse each time it changes:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\nano\NanoPwmFade.hex --ms 2100

using ChipSharp.Hardware;

const int Led = 9;                  // D9: Timer1's PWM output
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
