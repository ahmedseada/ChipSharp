// A button toggles the Blue Pill's LED: each press turns it on or off, through a pin interrupt, while Main does nothing
// at all.
//
// Wiring (the board's labels): one leg of a push button to B12 (PB12, pin 28), its other leg to G (GND). The button
// needs no resistor: Pin.Input with Pull.Up turns the pin's pull-up on, so the pin is high until the button takes it to
// GND, and Pin.WatchFalling starts the pin event, so the chip runs the [Interrupt(Event.Pin)] method each time the pin
// goes low (EXTI line 12, its interrupt EXTI15_10), whatever Main is doing. (A real button bounces, so one press may
// toggle the LED more than once.) The LED is the board's own, on PC13 (lit while low). The Pico's, the Uno's and the
// ESP32's examples use the same calls.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\BluePillButton.dll -t bluepill
// Flash:     chipsharp flash bin\Release\net10.0\BluePillButton.dll -t bluepill (see README.md)

using ChipSharp.Hardware;

Pin.Output(Program.Led);
Pin.Input(Program.Button, Pull.Up);  // high until pressed
Pin.WatchFalling(Program.Button);    // Pressed runs each time PB12 goes from high to low
while (true)
{
    // nothing to do here: the pin interrupt toggles the LED
}

partial class Program
{
    public const int Led = 45, Button = 28;   // PC13, PB12

    // Nothing in the program calls it: the chip does, when the pin goes low.
    [Interrupt(Event.Pin)]
    static void Pressed() => Pin.Toggle(Led);
}
