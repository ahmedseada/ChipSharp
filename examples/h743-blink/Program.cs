// Blinks the WeAct H743's own LED: on for half a second, off for half a second, forever.
//
// The LED is the blue one on PE3, pin 67 by ChipSharp's STM32H743 numbers (port * 16 + bit: E is port 4), lit while
// PE3 is high. It is examples\bluepill-blink with the board's pin. This runs on the STM32H743, not on .NET: build it
// with ChipSharp for the target "weact-h743", then flash the .elf through an ST-LINK on the SWD header (see README.md):
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\H743Blink.dll -t weact-h743   # chipsharp-output\weact-h743\H743Blink.elf
//     chipsharp flash bin\Release\net10.0\H743Blink.dll -t weact-h743   # builds it, then probe-rs
//
// (Run on .NET, Pin.Output throws.)

using ChipSharp.Hardware;

const int Led = 67;     // PE3: lit while high

Pin.Output(Led);
while (true)
{
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(500);
}
