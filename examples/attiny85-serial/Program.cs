// A count on an ATtiny85's console, once a second, with the chip's temperature. Not yet tried on a real chip.
//
// The ATtiny85 has no UART: ChipSharp sends the console's text bit by bit on a pin, PB3 (the chip's pin 2) on the target
// "attiny85", at 115200 baud, 8N1 (its "consoleTx"). Read it on the PC with a USB-UART adapter (CP2102, CH340G, PL2303)
// at 5 V logic: its RX to PB3, its GND to the chip's GND (pin 4), and a terminal at 115200 baud on the adapter's port.
// The temperature is the chip's own sensor against its 1.1 V reference, uncalibrated: some degrees off, as the
// datasheet says; whole degrees, as the double arithmetic that would write tenths (an add, a multiply: 3 to 4 KB each
// in software) would take most of the chip's 8 KB. Build and flash it as examples/attiny85-blink says, with
// Attiny85Serial.dll.
// Simulate it:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\attiny85\Attiny85Serial.hex --chip attiny85 --ms 2100 --adc temp=25C

using ChipSharp.Hardware;

Console.WriteLine("ChipSharp on an ATtiny85: a count every second");
for (var count = 0; ; count++)
{
    Console.WriteLine($"count {count}, {(int)Adc.Temperature()} C");
    Timing.DelayMilliseconds(1000);
}
