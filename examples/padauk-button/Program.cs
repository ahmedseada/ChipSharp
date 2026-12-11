// A button toggles an LED on a Padauk chip: each press turns it on or off, through a pin interrupt, while Main does
// nothing at all.
//
// Wiring (see README.md): an LED with its resistor from PA4 to GND; a push button between PA0 and GND. Pin.Input(PA0,
// Pull.Up) turns the chip's own pull-up on, which holds the pin high until the button is pressed. PA0 is not in every
// package: not in any SOT23-6, nor in the PFS172's and the PFS122's SOP8 (README.md lists the packages).
//
// Pin.WatchFalling starts the pin event; PA0 is one of the two pins with an interrupt on each of ChipSharp's Padauk chips
// (PB0 is the other), and from then on the chip runs the [Interrupt(Event.Pin)] method each time the pin goes low,
// whatever Main is doing. (A real button bounces, so one press may toggle the LED more than once.) It is the Uno's
// button with other pin numbers: the same C# builds for "uno" with D2 and D13.
// Build and flash it as examples/padauk-blink says, with PadaukButton.dll and the chip's board (-t pfs154-bare,
// -t pms171b-bare, ...). Simulate (PA0 high from the start, as its pull-up holds it, then pressed at 200 ms and 500 ms;
// chipsim's name for the chip: pfs154, pms171b, ...):
//   chipsim pfs154 chipsharp-output\pfs154-bare\PadaukButton.hex --ms 1000 --input PA0=low@200ms
//     --input PA0=high@300ms --input PA0=low@500ms --input PA0=high@600ms

using ChipSharp.Hardware;

Pin.Output(Led);
Pin.Input(Button, Pull.Up);
Pin.WatchFalling(Button);   // Pressed runs each time PA0 goes from high to low
while (true)
{
    // nothing to do here: the pin interrupt toggles the LED
}

partial class Program
{
    const int Led = 4;      // PA4
    const int Button = 0;   // PA0

    // Nothing in the program calls it: the chip does, when the pin goes low.
    [Interrupt(Event.Pin)]
    static void Pressed() => Pin.Toggle(Led);
}
