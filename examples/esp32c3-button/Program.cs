// The BOOT button toggles the LED on the ESP32-C3 SuperMini: each press turns it on or off, through a pin interrupt,
// while Main does nothing at all.
//
// Nothing needs wiring: the board's BOOT button is on GPIO 9, to GND (the board file's "BOOT"), and its blue LED on
// GPIO 8 ("LED", lit when the pin is low). Pin.Input with Pull.Up turns the pad's pull-up on, so the pin is high until the
// button takes it to GND, and Pin.WatchFalling starts the pin event, so the chip runs the [Interrupt(Event.Pin)] method
// each time the pin goes low, whatever Main is doing. (A real button bounces, so one press may toggle the LED more than
// once.) GPIO 9 is a strapping pin: held down at reset, BOOT starts the ROM's download mode instead of the program, which
// is what it is for; pressed once the program runs, it is a plain input. The Pico's, the Uno's and the STM8's examples
// use the same calls. Not yet tried on a real board.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32c3Button.dll -t esp32c3-supermini
// Flash:     chipsharp flash bin\Release\net10.0\Esp32c3Button.dll -t esp32c3-supermini (see README.md)

using ChipSharp.Hardware;

Pin.Output(Program.Led);
Pin.Input(Program.Button, Pull.Up);  // high until pressed
Pin.WatchFalling(Program.Button);    // Pressed runs each time GPIO 9 goes from high to low
while (true)
{
    // nothing to do here: the pin interrupt toggles the LED
}

partial class Program
{
    public const int Led = 8, Button = 9;

    // Nothing in the program calls it: the chip does, when the pin goes low.
    [Interrupt(Event.Pin)]
    static void Pressed() => Pin.Toggle(Led);
}
