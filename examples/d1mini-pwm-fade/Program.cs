// Fades the WEMOS D1 Mini's own LED down and up, forever: a PWM output at 1 kHz whose pulse grows from 0 to the whole
// period in a second, then shrinks back in another.
//
// Pwm.Output makes GPIO2 (the pin marked D4) a PWM output at 1000 Hz, a period of 1000 us: the ESP8266 has no PWM
// hardware a program can use, so the runtime makes it in software, FRC1's interrupt switching the pin at each edge
// (8 outputs at most, 1 to 1000 Hz). Pwm.PulseMicroseconds sets how long the pin is high in each period, which the eye
// sees as the LED's brightness. The board's blue LED is lit when its pin is low, so a longer pulse makes it darker:
// it starts fully lit, fades out in a second and comes back in the next.
//
// It is the fade of examples\stm8-pwm-fade with the D1 Mini's pin: the same C# builds for "pico" (any GPIO) or "uno"
// (D9) with another pin number. GPIO2 is a strapping pin that must be high when the chip starts, which the board's
// pull-up sees to; the program drives it only once it runs. Nothing to wire.
//
// Not yet tried on a real board: built and run in ChipSharp's simulator only (see README.md).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\D1MiniPwmFade.dll -t d1-mini
// Flash:     chipsharp flash bin\Release\net10.0\D1MiniPwmFade.dll -t d1-mini (see README.md)
// Simulate:  chipsim esp8266 chipsharp-output\d1-mini\D1MiniPwmFade.bin --ms 2100

using ChipSharp.Hardware;

const int Led = 2;                  // D4, the board's LED (lit when low)
const int Frequency = 1000;         // Hz: a period of 1000 us
const int Step = 20;                // us more, or less, every 20 ms: 50 steps a second

Pwm.Output(Led, Frequency);
while (true)
{
    for (int pulse = 0; pulse < 1000; pulse += Step)    // high longer: the LED dimmer
    {
        Pwm.PulseMicroseconds(Led, pulse);
        Timing.DelayMilliseconds(20);
    }

    for (int pulse = 1000; pulse > 0; pulse -= Step)    // and brighter again
    {
        Pwm.PulseMicroseconds(Led, pulse);
        Timing.DelayMilliseconds(20);
    }
}
