// The WeAct H743's key K1 toggles its LED: each press turns it on or off, through a pin interrupt, while Main does
// nothing at all.
//
// K1 is on PC13 (pin 45: port C is 2, 2 * 16 + 13), with a pull-down on the board, so the pin reads high while the key
// is pressed. Pin.Input with Pull.Down keeps the chip's own pull-down on too, and Pin.WatchRising starts the pin event,
// so the chip runs the [Interrupt(Event.Pin)] method each time the pin goes high (EXTI line 13, its interrupt
// EXTI15_10), whatever Main is doing. (A real key bounces, so one press may toggle the LED more than once.) The LED is
// the board's own, on PE3 (lit while high). The Pico's, the Uno's and the Blue Pill's examples use the same calls.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\H743Button.dll -t weact-h743
// Flash:     chipsharp flash bin\Release\net10.0\H743Button.dll -t weact-h743 (see README.md)

using ChipSharp.Hardware;

Pin.Output(Program.Led);
Pin.Input(Program.Key, Pull.Down);  // low until pressed
Pin.WatchRising(Program.Key);       // Pressed runs each time PC13 goes from low to high
while (true)
{
    // nothing to do here: the pin interrupt toggles the LED
}

partial class Program
{
    public const int Led = 67, Key = 45;   // PE3, PC13 (K1)

    // Nothing in the program calls it: the chip does, when the pin goes high.
    [Interrupt(Event.Pin)]
    static void Pressed() => Pin.Toggle(Led);
}
