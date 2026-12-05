// A button toggles an LED on an ATtiny85: each press turns it on or off, through a pin interrupt, while Main does nothing
// at all. Not yet tried on a real chip.
//
// Wire a push button between PB2 (the chip's pin 7) and GND, the usual Arduino way (INPUT_PULLUP): Pin.Input(2, Pull.Up)
// turns the pin's own pull-up on, which holds it high, and pressing the button takes it low. (The ATtiny85's pins have
// no pull-down.) The LED goes from PB4 (pin 3) through a 330 ohm resistor to GND.
//
// Pin.WatchFalling starts the pin event; PB2 is the chip's INT0, which catches every falling edge, and from then on the
// chip runs the [Interrupt(Event.Pin)] method each time the pin goes low, whatever Main is doing. (A real button
// bounces, so one press may toggle the LED more than once.) Build and flash it as examples/attiny85-blink says, with
// Attiny85Button.dll.
// Simulate it:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\attiny85\Attiny85Button.hex --chip attiny85 --ms 1000 --input PB2=low@200ms --input PB2=high@300ms --input PB2=low@500ms --input PB2=high@600ms

using ChipSharp.Hardware;

Pin.Output(4);              // the LED: lit while high
Pin.Input(2, Pull.Up);      // the button: high until pressed
Pin.WatchFalling(2);        // Pressed runs each time PB2 goes from high to low
while (true)
{
    // nothing to do here: the pin interrupt toggles the LED
}

partial class Program
{
    // Nothing in the program calls it: the chip does, when the pin goes low.
    [Interrupt(Event.Pin)]
    static void Pressed() => Pin.Toggle(4);
}
