// A button toggles the WEMOS D1 Mini's LED: each press turns it on or off, through a pin interrupt, while Main does
// nothing at all.
//
// Wiring (the board's labels): D5 (GPIO14) to one leg of a push button, its other leg to "G" (GND). The button needs no
// resistor: Pin.Input with Pull.Up turns the pad's pull-up on, so the pin is high until the button takes it to GND, and
// Pin.WatchFalling starts the pin event, so the chip runs the [Interrupt(Event.Pin)] method each time the pin goes low,
// whatever Main is doing. (A real button bounces, so one press may toggle the LED more than once.) The LED is the board's
// own, on D4 (GPIO2), lit when low. D5 is no strapping pin (D3, D4 and D8 are) and not the console's (TX, RX); D0
// (GPIO16) cannot be watched (it has no interrupt on the ESP8266). The Pico's, the Uno's and the ESP32s' examples use the
// same calls.
//
// Not yet tried on a real board: built and run in ChipSharp's simulator only (see README.md).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\D1MiniButton.dll -t d1-mini
// Flash:     chipsharp flash bin\Release\net10.0\D1MiniButton.dll -t d1-mini (see README.md)
// Simulate:  chipsim esp8266 chipsharp-output\d1-mini\D1MiniButton.bin --ms 1000 --input GPIO14=low@200ms --input GPIO14=high@400ms --input GPIO14=low@600ms --input GPIO14=high@800ms

using ChipSharp.Hardware;

Pin.Output(Program.Led);
Pin.Input(Program.Button, Pull.Up);  // high until pressed
Pin.WatchFalling(Program.Button);    // Pressed runs each time D5 goes from high to low
while (true)
{
    // nothing to do here: the pin interrupt toggles the LED
}

partial class Program
{
    public const int Led = 2, Button = 14;   // D4 (the board's LED), D5

    // Nothing in the program calls it: the chip does, when the pin goes low.
    [Interrupt(Event.Pin)]
    static void Pressed() => Pin.Toggle(Led);
}
