// Blinks the Arduino Nano's LED "L": on for half a second, off for half a second, forever.
//
// This runs on the Nano, not on .NET: build it with ChipSharp for the target "nano", then flash the .hex through the
// Nano's USB port with chipsharp flash (avr-serial), or run it in Wokwi or the simulator (see README.md):
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\NanoBlink.dll -t nano       # chipsharp-output\nano\NanoBlink.hex
//     chipsharp flash bin\Release\net10.0\NanoBlink.dll -t nano       # builds it, then writes it through the Nano's port
//     node ..\..\tools\avr-sim\run.mjs chipsharp-output\nano\NanoBlink.hex --ms 1600
//
// A Nano whose upload fails at 115200 baud likely has the old bootloader: flash it with -t nano-old-bootloader. The
// program is examples/uno-blink's, line for line: the Nano numbers its pins as the Uno does. (Run on .NET, Pin.Output
// throws.) The LED "L" is on D13 (pin 13). diagram.json, Wokwi's circuit, also has an LED on D13 and GND, which blinks
// with it; on a real board put a 220 ohm resistor in series with such an LED (Wokwi needs none).

using ChipSharp.Hardware;

Pin.Output(13);
while (true)
{
    Pin.Toggle(13);
    Timing.DelayMilliseconds(500);
}
