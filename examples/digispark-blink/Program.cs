// Blinks the Digispark's LED: on for half a second, off for half a second, forever. Not yet tried on a real board.
//
// This runs on the Digispark (an ATtiny85 at 16.5 MHz with the micronucleus bootloader), not on .NET: build it with
// ChipSharp for the target "digispark", then flash the .hex through the board's USB plug with chipsharp flash
// (micronucleus: plug the board in when it asks), see README.md:
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\DigisparkBlink.dll -t digispark      # chipsharp-output\digispark\DigisparkBlink.hex
//     chipsharp flash bin\Release\net10.0\DigisparkBlink.dll -t digispark      # builds it, then micronucleus --run
//
// The LED is on P1 (PB1) on the Digispark's Model A, the common one, lit while the pin is high (on the Model B it is on
// P0: change Led to 0). Pin.Output(1) makes the pin drive what its latch holds, low from start-up, so the LED starts
// off; each Toggle turns it on or off. (Run on .NET, Pin.Output throws.)
// Simulate it:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\digispark\DigisparkBlink.hex --chip attiny85 --board digispark --ms 1600

using ChipSharp.Hardware;

const int Led = 1;          // P1: the Model A's LED, lit when high

Pin.Output(Led);
while (true)
{
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(500);
}
