// Blinks an LED on a Padauk chip's PA4: on for half a second, off for half a second, forever.
//
// The same C# runs on each of ChipSharp's six Padauk chips: the PFS154, PFS172 and PFS122 (flash) and the PMS154C,
// PMS171B and PMS152 (one-time programmable). It runs on the chip, not on .NET: build it with ChipSharp for the chip's
// board, "<chip>-bare", then write the .hex into the chip in the Easy PDK programmer's socket with chipsharp flash
// (easypdkprog), or run it in chipsim (README.md):
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\PadaukBlink.dll -t pfs154-bare   # chipsharp-output\pfs154-bare\*.hex
//     chipsharp flash bin\Release\net10.0\PadaukBlink.dll -t pfs154-bare   # builds it, then easypdkprog writes it
//     chipsim pfs154 chipsharp-output\pfs154-bare\PadaukBlink.hex --ms 2000
//
// For another chip, its board and its chipsim name: -t pms171b-bare and chipsim pms171b, and so on. A one-time
// programmable chip (the PMS ones) is written once, for good: run the program in chipsim first.
//
// (Run on .NET, Pin.Output throws.) It is the Pico's and the Uno's blink with another pin number: the same C# builds
// for "pico" with 25, for "uno" with 13. Wiring: an LED with its resistor from PA4 (pin 4 by ChipSharp's numbers,
// port * 8 + bit) to GND. Every package of the six chips has PA4.

using ChipSharp.Hardware;

const int Led = 4;      // PA4

Pin.Output(Led);
while (true)
{
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(500);
}
