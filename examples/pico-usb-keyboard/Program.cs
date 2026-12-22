// The Raspberry Pi Pico as a USB keyboard: each press of a button types a line on the PC, wherever its cursor is. Not yet
// tried on a real board.
//
// Wire a push button between GPIO 15 and GND: the pad's pull-up (Pull.Up) holds the pin high, and pressing the button
// takes it low. The program types nothing before the button is pressed, not even when it is plugged in: a board that types
// on its own is hard to stop. The console's serial port stays beside the keyboard, on the same cable.
//
// UsbKeyboard.Type presses the keys of the US English layout: on a PC set to another one, other letters may come. Build
// and flash it with ChipSharp for the target "pico-usb", as README.md says.

using ChipSharp.Hardware;

const int Button = 15;

Pin.Input(Button, Pull.Up);          // the button: high until pressed
Timing.DelayMilliseconds(10);        // the pull-up takes a moment to raise the pin
var presses = 0;
while (true)
{
    while (Pin.Read(Button))
    {
        // wait for the press
    }

    presses++;
    UsbKeyboard.Type("Hello from ChipSharp. ");
    Console.WriteLine($"typed {presses}, Caps Lock {(UsbKeyboard.CapsLock ? "on" : "off")}");

    Timing.DelayMilliseconds(20);    // the contacts bounce
    while (!Pin.Read(Button))
    {
        // and for the button to be let go: one line a press, however long it is held
    }

    Timing.DelayMilliseconds(20);
}
