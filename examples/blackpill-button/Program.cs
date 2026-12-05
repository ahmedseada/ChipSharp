// The Black Pill's KEY button toggles its LED: each press turns it on or off, through a pin interrupt, while Main does
// nothing at all.
//
// Wiring: none. The KEY button is the board's own, on PA0 (pin 0), wired through a resistor to GND, so the pin reads
// low while it is pressed: Pin.Input with Pull.Up turns the pin's pull-up on, so the pin is high until the button takes
// it to GND, and Pin.WatchFalling starts the pin event, so the chip runs the [Interrupt(Event.Pin)] method each time the
// pin goes low (EXTI line 0, its interrupt EXTI0), whatever Main is doing. (A real button bounces, so one press may
// toggle the LED more than once.) The LED is the board's blue one, on PC13 (lit while low). It is
// examples\bluepill-button with the board's own button in place of one on PB12.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\BlackPillButton.dll -t blackpill-f411
// Flash:     chipsharp flash bin\Release\net10.0\BlackPillButton.dll -t blackpill-f411 (see README.md)

using ChipSharp.Hardware;

Pin.Output(Program.Led);
Pin.Input(Program.Key, Pull.Up);  // high until pressed
Pin.WatchFalling(Program.Key);    // Pressed runs each time PA0 goes from high to low
while (true)
{
    // nothing to do here: the pin interrupt toggles the LED
}

partial class Program
{
    public const int Led = 45, Key = 0;   // PC13, PA0

    // Nothing in the program calls it: the chip does, when the pin goes low.
    [Interrupt(Event.Pin)]
    static void Pressed() => Pin.Toggle(Led);
}
