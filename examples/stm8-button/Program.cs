// A button toggles the blue STM8S103F3P6 board's LED: each press turns it on or off, through a pin interrupt, while
// Main does nothing at all.
//
// Wiring: PD4 (D4 on the board) to one leg of a push button, its other leg to GND. The button needs no resistor:
// Pin.Input with Pull.Up turns the pin's pull-up on, so the pin is high until the button takes it to GND, and
// Pin.WatchFalling starts the pin event, so the chip runs the [Interrupt(Event.Pin)] method each time the pin goes low,
// whatever Main is doing. (A real button bounces, so one press may toggle the LED more than once.) The LED is the
// board's own, on PB5, wired from 3.3 V through a resistor: lit while PB5 is low. The STM8 has no pull-down, so a
// button to GND with Pull.Up is the way. The Pico's, the Uno's and the CH32V003's button examples use the same calls,
// with their own pins.
//
// Build and flash it as examples/stm8-blink says, with Stm8Button.dll:
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Stm8Button.dll -t stm8s103-board
//     chipsharp flash bin\Release\net10.0\Stm8Button.dll -t stm8s103-board
// Without a board, chipsim presses the button at 200 ms and lets it go at 400 ms:
//     chipsim stm8s103 chipsharp-output\stm8s103-board\Stm8Button.hex --ms 1600 --input PD4=low@200ms --input PD4=high@400ms

using ChipSharp.Hardware;

Pin.Output(Program.Led);             // low: lit
Pin.Input(Program.Button, Pull.Up);  // high until pressed
Pin.WatchFalling(Program.Button);    // Pressed runs each time PD4 goes from high to low
while (true)
{
    // nothing to do here: the pin interrupt toggles the LED
}

partial class Program
{
    public const int Led = 13;       // PB5, the board's LED (port * 8 + bit)
    public const int Button = 28;    // PD4

    // Nothing in the program calls it: the chip does, when the pin goes low.
    [Interrupt(Event.Pin)]
    static void Pressed() => Pin.Toggle(Led);
}
