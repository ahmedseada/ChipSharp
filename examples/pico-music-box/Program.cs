// A music box: a press of the button plays a tune on a DFPlayer Mini and turns a figure on a stepper motor behind a TMC2209
// driver; both stop when the tune ends, or at the next press. Nothing plays and nothing turns before the button is
// pressed. Not yet tried on real parts.
//
// Two serial ports: the player on UART1 at 9600 baud, the driver's settings on UART0 at 115200, which is free because the
// console is the Pico's own USB port (the target "pico-usb"). StepDir moves the motor with the driver's STEP and DIR pins;
// Tmc2209 gives it its current over the serial port before its outputs go on. README.md has the wiring and the card's files.
// No heap.

using ChipSharp.Components;
using ChipSharp.Hardware;

const int Button = 15;
const int Tune = 1;                  // the card's MP3/0001.mp3
const int MotorCurrent = 400;        // mA in each coil: not more than your motor's plate says
const int Microsteps = 16;
const int Turn = 200 * Microsteps;   // a 1.8-degree motor's steps

Pin.Input(Button, Pull.Up);          // to GND: high until pressed
var table = new StepDir(step: 2, dir: 3, enable: 6);
table.Enable(false);                 // the driver's outputs off until a tune plays

Uart.Open(1, tx: 4, rx: 5, baud: 9600);
var player = new DfPlayer(port: 1);
if (!player.Open() || !player.Volume(15))
{
    Console.WriteLine($"The player is not ready: {player.Error}");
    return;
}

Uart.Open(0, tx: 0, rx: 1, baud: 115200);
var driver = new Tmc2209(port: 0);
if (!driver.Open() || !driver.Current(MotorCurrent) || !driver.Microsteps(Microsteps))
{
    Console.WriteLine($"The stepper driver is not ready: {driver.Status}");
    return;
}

Console.WriteLine("Ready: press the button");
while (true)
{
    Press();
    if (!player.PlayMp3(Tune))
    {
        Console.WriteLine($"The tune does not play: {player.Error}");
        continue;
    }

    Console.WriteLine("Playing");
    table.Enable(true);
    var playing = true;
    while (playing)
    {
        if (!table.Moving)
        {
            table.Move(Turn, stepsPerSecond: Turn / 8);   // a turn in 8 seconds, slow enough to start at once
        }

        table.Update();
        switch (player.Poll(out var value))
        {
            case DfPlayerEvent.Finished:
                playing = false;
                break;
            case DfPlayerEvent.Failed:
                Console.WriteLine($"The tune does not play: {(DfPlayerError)value}");
                playing = false;
                break;
        }

        if (!Pin.Read(Button))
        {
            player.Stop();
            playing = false;
        }
    }

    table.Move(0, stepsPerSecond: 1);    // what is left of the turn is dropped
    table.Enable(false);
    Console.WriteLine("Done");
}

// Waits until the button is up, then for its next press.
static void Press()
{
    while (!Pin.Read(Button))
    {
    }

    Timing.DelayMilliseconds(20);    // the contacts bounce
    while (Pin.Read(Button))
    {
    }

    Timing.DelayMilliseconds(20);
    while (!Pin.Read(Button))
    {
    }

    Timing.DelayMilliseconds(20);
}
