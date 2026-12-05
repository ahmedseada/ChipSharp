// A button toggles the nRF52840 SuperMini's LED: each press turns it on or off, through a pin interrupt, while Main
// does nothing at all.
//
// Wiring (the board's pins): one leg of a push button to P0.22 (pin 22, the Pro Micro's D4), its other leg to GND. The
// button needs no resistor: Pin.Input with Pull.Up turns the pin's pull-up on, so the pin is high until the button
// takes it to GND, and Pin.WatchFalling starts the pin event, so the chip runs the [Interrupt(Event.Pin)] method each
// time the pin goes low (a GPIOTE channel's IN event), whatever Main is doing. (A real button bounces, so one press may
// toggle the LED more than once.) The LED is the board's own, on P0.15 (lit while high). The Blue Pill's, the Pico's
// and the ESP32's examples use the same calls.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Nrf52840Button.dll -t nrf52840-supermini
// Flash:     chipsharp flash bin\Release\net10.0\Nrf52840Button.dll -t nrf52840-supermini (see README.md)

using ChipSharp.Hardware;

Pin.Output(Program.Led);
Pin.Input(Program.Button, Pull.Up);  // high until pressed
Pin.WatchFalling(Program.Button);    // Pressed runs each time P0.22 goes from high to low
while (true)
{
    // nothing to do here: the pin interrupt toggles the LED
}

partial class Program
{
    public const int Led = 15, Button = 22;   // P0.15, P0.22

    // Nothing in the program calls it: the chip does, when the pin goes low.
    [Interrupt(Event.Pin)]
    static void Pressed() => Pin.Toggle(Led);
}
