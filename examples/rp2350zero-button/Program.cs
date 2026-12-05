// A button toggles an LED on the Waveshare RP2350-Zero: each press turns it on or off, through a pin interrupt, while
// Main does nothing at all.
//
// Wire a push button between GPIO 14 and GND: the pad's pull-up (Pull.Up) holds the pin high, and pressing the button
// takes it low. (The Pico's example wires its button to 3.3 V against the pull-down; on an RP2350 A2 a pull-down cannot
// pull a pin back down once it has been high, erratum RP2350-E9, so this one uses the pull-up, which works on every
// RP2350.) Pin.WatchFalling starts the pin event; from then on the chip runs the [Interrupt(Event.Pin)] method each time
// the pin goes low, whatever Main is doing. (A real button bounces, so one press may toggle the LED more than once.) The
// LED is your own, on GPIO 15 through a resistor, as examples\rp2350zero-blink says. Build it with ChipSharp for the
// target "rp2350-zero":
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Rp2350ZeroButton.dll -t rp2350-zero
//     chipsharp flash bin\Release\net10.0\Rp2350ZeroButton.dll -t rp2350-zero   # BOOT held while plugging in

using ChipSharp.Hardware;

Pin.Output(15);            // your LED, through its resistor
Pin.Input(14, Pull.Up);    // the button, to GND: high until pressed
Pin.WatchFalling(14);      // Pressed runs each time GPIO 14 goes from high to low
while (true)
{
    // nothing to do here: the pin interrupt toggles the LED
}

partial class Program
{
    // Nothing in the program calls it: the chip does, when the pin goes low.
    [Interrupt(Event.Pin)]
    static void Pressed() => Pin.Toggle(15);
}
