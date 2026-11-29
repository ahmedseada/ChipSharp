// A button toggles the Arduino Nano's LED "L" (D13): each press turns it on or off, through a pin interrupt, while
// Main does nothing at all.
//
// Wire a push button between D2 and GND, the usual Arduino way (INPUT_PULLUP): Pin.Input(2, Pull.Up) turns the pin's
// own pull-up on, which holds it high, and pressing the button takes it low. Then nothing else is needed, on a real
// board or in Wokwi. (An ATmega328P's pins have no pull-down, so a button to 5 V would need a resistor to GND, else
// the pin floats while it is up.)
//
// Pin.WatchFalling starts the pin event; D2 is the chip's INT0, which catches every falling edge, and from then on the
// chip runs the [Interrupt(Event.Pin)] method each time the pin goes low, whatever Main is doing. (A real button
// bounces, so one press may toggle the LED more than once; Wokwi's button in diagram.json does not: "bounce": "0".)
// It is examples/uno-button's program, line for line. Build and flash it as examples/nano-blink says, with
// NanoButton.dll; simulate it with the button pressed at 0.2 s and at 0.5 s, 100 ms each:
//   node ..\..\tools\avr-sim\run.mjs chipsharp-output\nano\NanoButton.hex --ms 1000 --input D2=low@200ms --input D2=high@300ms --input D2=low@500ms --input D2=high@600ms

using ChipSharp.Hardware;

Pin.Output(13);             // the LED "L"
Pin.Input(2, Pull.Up);      // the button: high until pressed
Pin.WatchFalling(2);        // Pressed runs each time D2 goes from high to low
while (true)
{
    // nothing to do here: the pin interrupt toggles the LED
}

partial class Program
{
    // Nothing in the program calls it: the chip does, when the pin goes low.
    [Interrupt(Event.Pin)]
    static void Pressed() => Pin.Toggle(13);
}
