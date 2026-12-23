// Blinks the NUCLEO-H743ZI2's green LED, LD1: on for half a second, off for half a second, forever.
//
// LD1 is on PB0, pin 16 by ChipSharp's STM32H743 numbers (port * 16 + bit: B is port 1), lit while PB0 is high (ST's
// UM2407 7.6.1, with SB39 on, as the board comes). LD2, the yellow one, is PE1 (pin 65) and LD3, the red one, PB14
// (pin 30): put either in Led to blink it instead. The WeAct board's examples (h743-*) blink PE3, which on the Nucleo
// is no LED, hence this one. It is examples\h743-blink with the Nucleo's LED. Build it with ChipSharp for the target
// "nucleo-h743zi2", then flash it through the board's own STLINK-V3E (see README.md):
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\NucleoH743zi2Blink.dll -t nucleo-h743zi2
//     chipsharp flash bin\Release\net10.0\NucleoH743zi2Blink.dll -t nucleo-h743zi2
//
// (Run on .NET, Pin.Output throws.)

using ChipSharp.Hardware;

const int Led = 16;     // PB0: LD1, green, lit while high

Pin.Output(Led);
while (true)
{
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(500);
}
