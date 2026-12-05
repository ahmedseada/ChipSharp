// A count on the Digispark's console, once a second, with the time since start-up, and the LED blinking with it.
// Not yet tried on a real board.
//
// The ATtiny85 has no UART: ChipSharp sends the console's text bit by bit on a pin, the Digispark's P0 (PB0), at 115200
// baud, 8N1 (the board's "consoleTx"). Read it on the PC with a USB-UART adapter (CP2102, CH340G, PL2303) at 5 V logic:
// its RX to P0, its GND to the Digispark's GND, and a terminal at 115200 baud on the adapter's port (the Arduino IDE's
// serial monitor, PuTTY). The Digispark's own USB plug is the bootloader's only: it is no serial port. The console has
// no input on this chip (Console.Read is refused). Build and flash it as examples/digispark-blink says, with
// DigisparkSerial.dll.
// Simulate it:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\digispark\DigisparkSerial.hex --chip attiny85 --board digispark --ms 2100

using ChipSharp.Hardware;

const int Led = 1;          // P1: the Model A's LED

Pin.Output(Led);
Console.WriteLine("ChipSharp on a Digispark: a count every second");
for (var count = 0; ; count++)
{
    Console.WriteLine($"count {count}, up {Environment.TickCount64} ms");
    Pin.Toggle(Led);
    Timing.DelayMilliseconds(1000);
}
