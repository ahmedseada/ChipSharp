// Blinks the Arduino Nano's LED "L": on for half a second, off for half a second, forever.
//
// This runs on the Nano, not on .NET: build it with ChipSharp for the target "nano", then flash the .hex through the
// Nano's USB port with chipsharp flash (avrdude), as README.md says:
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\NanoBlink.dll -t nano       # chipsharp-output\nano\NanoBlink.hex
//     chipsharp flash bin\Release\net10.0\NanoBlink.dll -t nano       # builds it, then avrdude -P <the Nano's port>
//
// A Nano whose upload fails at 115200 baud likely has the old bootloader: flash it with -t nano-old-bootloader. The
// program is examples/uno-blink's, line for line: the Nano numbers its pins as the Uno does. (Run on .NET, Pin.Output
// throws.) The LED "L" is on D13 (pin 13); an LED of your own from D13 to GND, through a 220 ohm resistor, blinks with
// it.

using ChipSharp.Hardware;

Pin.Output(13);
while (true)
{
    Pin.Toggle(13);
    Timing.DelayMilliseconds(500);
}
