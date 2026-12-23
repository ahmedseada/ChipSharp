// Blinks an LED on an ATmega328P on its own, on a breadboard: on for half a second, off for half a second, forever.
// Not yet tried on a real chip.
//
// This runs on the bare chip (an ATmega328P-PU in its DIP-28, no bootloader), not on .NET: build it with ChipSharp for
// the target "atmega328p-bare" (8 MHz from the chip's own oscillator, the fuses as they came) or
// "atmega328p-bare-16mhz" (a 16 MHz crystal), then flash the .hex through ISP, a USBASP or an Arduino Uno running
// ArduinoISP, with chipsharp flash (see README.md):
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Atmega328pBlink.dll -t atmega328p-bare     # chipsharp-output\atmega328p-bare\Atmega328pBlink.hex
//     chipsharp flash bin\Release\net10.0\Atmega328pBlink.dll -t atmega328p-bare --programmer usbasp
//     node ..\..\tools\avr-sim\run.mjs chipsharp-output\atmega328p-bare\Atmega328pBlink.hex --clock 8000000 --ms 1600
//
// The chip has no LED of its own: wire one from D13 (PB5, the DIP-28's pin 19) through a 1 kOhm resistor to GND, as
// the Uno's LED "L" is. Pin 19 is also the ISP's SCK, so the LED flickers while the chip is written, and does no harm.
// The pins are the Uno's numbers, so this is examples/uno-blink's program with the LED's pin named. (Run on .NET,
// Pin.Output throws.)

using ChipSharp.Hardware;

const int Led = 13;         // D13: PB5, the DIP-28's pin 19

Pin.Output(Led);
while (true)
{
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(500);
}
