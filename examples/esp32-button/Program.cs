// A button toggles an LED on the ESP32-DevKitC: each press turns it on or off, through a pin interrupt, while Main does
// nothing at all.
//
// Wiring (the board's labels): GPIO 23 ("23") to the LED's anode through a resistor of 220 ohm, the LED's cathode to
// "GND"; GPIO 19 ("19") to one leg of a push button, its other leg to "GND". The button needs no resistor: Pin.Input
// with Pull.Up turns the pad's pull-up on, so the pin is high until the button takes it to GND, and Pin.WatchFalling
// starts the pin event, so the chip runs the [Interrupt(Event.Pin)] method each time the pin goes low, whatever Main is
// doing. (A real button bounces, so one press may toggle the LED more than once.) GPIO 19 is a digital pad, whose pull
// is the IO MUX's: the RTC pads (0, 2, 4, 12-15, 25-27, 32-39) take theirs in RTCIO, which the runtime does too, and
// GPIO 34-39 have none at all. GPIO 23 and 19 are not strapping pins, flash pins or the console's; the Pico's, the
// Uno's and the ESP32-C5's examples use the same calls.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32Button.dll -t esp32-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32Button.dll -t esp32-devkitc (see README.md)
// Simulate:  chipsim esp32 chipsharp-output\esp32-devkitc\Esp32Button.rom.bin --ms 1600 --input GPIO19=low@200ms --input GPIO19=high@400ms --input GPIO19=low@600ms --input GPIO19=high@800ms

using ChipSharp.Hardware;

Pin.Output(Program.Led);
Pin.Input(Program.Button, Pull.Up);  // high until pressed
Pin.WatchFalling(Program.Button);    // Pressed runs each time GPIO 19 goes from high to low
while (true)
{
    // nothing to do here: the pin interrupt toggles the LED
}

partial class Program
{
    public const int Led = 23, Button = 19;

    // Nothing in the program calls it: the chip does, when the pin goes low.
    [Interrupt(Event.Pin)]
    static void Pressed() => Pin.Toggle(Led);
}
