// Blinks an LED on an ATtiny85's PB4: on for half a second, off for half a second, forever. Not yet tried on a real chip.
//
// This runs on the ATtiny85 on its own (a DIP-8 on a breadboard, 8 MHz from its internal oscillator), not on .NET:
// build it with ChipSharp for the target "attiny85", then flash the .hex through an Arduino Uno running the ArduinoISP
// sketch with chipsharp flash (avr-serial; give it the Uno's port), see README.md:
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Attiny85Blink.dll -t attiny85        # chipsharp-output\attiny85\Attiny85Blink.hex
//     chipsharp flash bin\Release\net10.0\Attiny85Blink.dll -t attiny85 --port COM5
//
// The LED is wired from PB4 (the chip's pin 3) through a 330 ohm resistor to GND: lit while the pin is high. PB4 is
// free of the ISP lines (PB0-PB2, PB5), so the Uno can stay wired while the program runs. (Run on .NET, Pin.Output
// throws.)
// Simulate it:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\attiny85\Attiny85Blink.hex --chip attiny85 --ms 1600

using ChipSharp.Hardware;

const int Led = 4;          // PB4: the LED, lit when high

Pin.Output(Led);
while (true)
{
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(500);
}
