// Blinks an LED on an ATtiny85's PB1 from a timer interrupt: on for half a second, off for half a second, forever,
// while Main does nothing at all. Not yet tried on a real chip. Not yet tried on a real board.
//
// Timing.EveryMilliseconds starts the timer event (Timer0's compare A, on the ATtiny85); from then on the chip runs the
// [Interrupt(Event.Timer)] method every 500 ms, whatever Main is doing. PB1 is the Digispark's LED (P1, on its Model
// A), so the same program builds for both targets: "attiny85", the chip on its own at 8 MHz with an LED of your own on
// PB1 (the chip's pin 6, through a 330 ohm resistor to GND), and "digispark" at 16.5 MHz. Build and flash it as
// examples/attiny85-blink (or examples/digispark-blink) says, with Attiny85TimerBlink.dll; simulate it:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\attiny85\Attiny85TimerBlink.hex --chip attiny85 --ms 1600
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\digispark\Attiny85TimerBlink.hex --chip attiny85 --board digispark --ms 1600

using ChipSharp.Hardware;

const int Led = 1;              // PB1: the Digispark's LED (P1), lit when high

Pin.Output(Led);
Timing.EveryMilliseconds(500);  // Toggle runs 500 ms from now, and every 500 ms after that
while (true)
{
    // nothing to do here: the timer interrupt blinks the LED
}

partial class Program
{
    // Nothing in the program calls it: the chip does, when the timer fires.
    [Interrupt(Event.Timer)]
    static void Toggle() => Pin.Toggle(1);
}
