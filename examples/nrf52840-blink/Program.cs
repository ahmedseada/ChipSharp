// Blinks the nRF52840 SuperMini's own LED: on for half a second, off for half a second, forever.
//
// The LED is on P0.15, pin 15 by ChipSharp's nRF52840 numbers (port * 32 + bit), lit while the pin is high. Toggling it
// does not care which level is "on", so the program just toggles. It is examples\bluepill-blink with the board's pin.
// This runs on the nRF52840, not on .NET: build it with ChipSharp for the target "nrf52840-supermini", then copy the
// .uf2 onto the board's NICENANO drive (double-tap its reset button to show it; see README.md):
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Nrf52840Blink.dll -t nrf52840-supermini   # ...\Nrf52840Blink.uf2
//     chipsharp flash bin\Release\net10.0\Nrf52840Blink.dll -t nrf52840-supermini   # builds it, then copies it
//
// (Run on .NET, Pin.Output throws.)

using ChipSharp.Hardware;

const int Led = 15;     // P0.15: lit while high

Pin.Output(Led);
while (true)
{
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(500);
}
