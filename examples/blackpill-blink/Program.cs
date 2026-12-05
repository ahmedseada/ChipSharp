// Blinks the Black Pill's own LED: on for half a second, off for half a second, forever.
//
// The LED is the blue one on PC13, pin 45 by ChipSharp's STM32F411 numbers (port * 16 + bit), wired from 3.3 V through
// a resistor to the pin: it is lit while PC13 is low. Toggling it does not care which level is "on", so the program just
// toggles. It is examples\bluepill-blink on the STM32F411CE: the same pin, the same program. This runs on the chip, not
// on .NET: build it with ChipSharp for the target "blackpill-f411", then flash the .elf through an ST-LINK on the SWD
// header (see README.md):
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\BlackPillBlink.dll -t blackpill-f411   # chipsharp-output\blackpill-f411\BlackPillBlink.elf
//     chipsharp flash bin\Release\net10.0\BlackPillBlink.dll -t blackpill-f411   # builds it, then probe-rs
//
// (Run on .NET, Pin.Output throws.)

using ChipSharp.Hardware;

const int Led = 45;     // PC13: lit while low

Pin.Output(Led);
while (true)
{
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(500);
}
