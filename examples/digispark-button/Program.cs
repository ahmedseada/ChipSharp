// A button toggles the Digispark's LED: each press turns it on or off, through a pin interrupt, while Main does nothing
// at all. Not yet tried on a real board.
//
// Wire a push button between P2 (PB2) and GND, the usual Arduino way (INPUT_PULLUP): Pin.Input(2, Pull.Up) turns the
// pin's own pull-up on, which holds it high, and pressing the button takes it low. (The ATtiny85's pins have no
// pull-down.) The LED is the Digispark's own, on P1 (PB1) on its Model A, lit while the pin is high (on the Model B it
// is on P0: change Led to 0).
//
// Pin.WatchFalling starts the pin event; P2 is the chip's INT0, which catches every falling edge, and from then on the
// chip runs the [Interrupt(Event.Pin)] method each time the pin goes low, whatever Main is doing. (A real button
// bounces, so one press may toggle the LED more than once.) It is examples/attiny85-button with the Digispark's LED:
// that one lights PB4, which on the Digispark is the USB's D+. Build and flash it as examples/digispark-blink says,
// with DigisparkButton.dll; simulate it with the button pressed at 0.2 s and at 0.5 s, 100 ms each:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\digispark\DigisparkButton.hex --chip attiny85 --board digispark --ms 1000 --input PB2=low@200ms --input PB2=high@300ms --input PB2=low@500ms --input PB2=high@600ms

using ChipSharp.Hardware;

const int Led = 1;          // P1: the Model A's LED, lit when high
const int Button = 2;       // P2: INT0

Pin.Output(Led);
Pin.Input(Button, Pull.Up); // the button: high until pressed
Pin.WatchFalling(Button);   // Pressed runs each time P2 goes from high to low
while (true)
{
    // nothing to do here: the pin interrupt toggles the LED
}

partial class Program
{
    // Nothing in the program calls it: the chip does, when the pin goes low.
    [Interrupt(Event.Pin)]
    static void Pressed() => Pin.Toggle(1);
}
