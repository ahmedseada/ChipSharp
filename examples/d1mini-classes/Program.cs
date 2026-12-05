// A traffic light for the WEMOS D1 Mini that shows what its heap is for, M3 style: a record struct for each lane, a class
// for each signal, an iterator for the steps of a turn, a List of lanes, strings, and a button whose interrupt cuts a green
// short. It is the ESP32's examples\esp32-classes with the D1 Mini's pins.
//
// Two lanes take turns. In each turn the lane goes green (4 s), yellow (1 s), red (2 s, both lanes red). The console
// (UART0, on the board's USB port: 115200 baud) says each second what the turn is and what the signal shows:
//   turn 1   signal: green 4
//   turn 1   signal: green 3
//   turn 1   signal: yellow 1
//   turn 1   signal: red 2
//   turn 1 : green cut short
//   turn 2   signal: green 4
// A press of the button (an interrupt that only sets a flag) ends the current green at once.
//
// Wiring (the board's labels; each LED's anode to its pin through a resistor of 220 ohm, its cathode to "G"):
//   lane 1: red D1 (GPIO5), yellow D2 (GPIO4), green D5 (GPIO14)
//   lane 2: red D6 (GPIO12), yellow D7 (GPIO13), green D0 (GPIO16)
//   button: D3 (GPIO0) to one leg of a push button, the other leg to "G" (Pull.Up, and the board's own pull-up: no
//           resistor). D3 is a strapping pin: do not hold the button while the board starts, or the chip waits to be
//           flashed instead.
// The board's LED (D4) is left alone; D8 (GPIO15) is a strapping pin the board pulls down; TX and RX are the console's.
//
// Not yet tried on a real board: built and run in ChipSharp's simulator only (see README.md).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\D1MiniClasses.dll -t d1-mini
// Flash:     chipsharp flash bin\Release\net10.0\D1MiniClasses.dll -t d1-mini (see README.md)
// Simulate (the button pressed at 2.5 s, during lane 1's green):
//   chipsim esp8266 chipsharp-output\d1-mini\D1MiniClasses.bin --ms 16000 --input GPIO0=low@2500ms --input GPIO0=high@2700ms

using System;
using System.Collections.Generic;
using ChipSharp.Hardware;

var lanes = new List<Lane>
{
    new Lane(1, Red: 5, Yellow: 4, Green: 14),     // D1, D2, D5
    new Lane(2, Red: 12, Yellow: 13, Green: 16),   // D6, D7, D0
};

Button.Watch();
var signals = new List<Signal>();
foreach (var lane in lanes)
{
    signals.Add(new Signal(lane));
}

while (true)
{
    for (int i = 0; i < signals.Count; i++)
    {
        signals[i].Turn();
    }
}

enum Light { Red, Yellow, Green }

// One lane's three pins: a value, kept in a list.
readonly record struct Lane(int Number, int Red, int Yellow, int Green);

// The button on D3 (GPIO0). Its interrupt only sets a flag: a handler must not wait, create objects or store them.
static class Button
{
    const int PinNumber = 0;   // D3

    // set by the interrupt, read and cleared by the main loop, so it must be volatile
    static volatile bool pressed;

    public static bool WasPressed => pressed;

    public static void Watch()
    {
        Pin.Input(PinNumber, Pull.Up);   // the button to GND: high until pressed
        Pin.WatchFalling(PinNumber);     // a press runs Pressed() below
    }

    public static void Forget() => pressed = false;

    [Interrupt(Event.Pin)]
    static void Pressed() => pressed = true;
}

// A lane's signal: shows one light at a time and runs the lane's turn.
sealed class Signal
{
    readonly Lane lane;
    static int turns;

    public Signal(Lane lane)
    {
        this.lane = lane;
        Pin.Output(lane.Red);
        Pin.Output(lane.Yellow);
        Pin.Output(lane.Green);
        Show(Light.Red);                 // every lane starts at red
    }

    void Show(Light light)
    {
        Pin.Write(lane.Red, light == Light.Red);
        Pin.Write(lane.Yellow, light == Light.Yellow);
        Pin.Write(lane.Green, light == Light.Green);
    }

    // The turn's steps, one per second: the light, and the seconds left of its step (Turn skips the rest of a green
    // the button cuts).
    static IEnumerable<(Light Light, int Left)> Steps()
    {
        for (int left = 4; left > 0; left--)
        {
            yield return (Light.Green, left);
        }

        yield return (Light.Yellow, 1);
        for (int left = 2; left > 0; left--)
        {
            yield return (Light.Red, left);
        }
    }

    public void Turn()
    {
        turns++;
        Button.Forget();                 // a press before this green doesn't count
        var cut = false;
        foreach (var (light, left) in Steps())
        {
            if (cut && light == Light.Green)
            {
                continue;                // the rest of the green is skipped
            }

            Show(light);
            Console.WriteLine($"turn {turns}   signal: {light.ToString().ToLowerInvariant()} {left}");
            for (int waited = 0; waited < 1000; waited += 10)
            {
                if (light == Light.Green && Button.WasPressed)
                {
                    cut = true;          // cut at once, not at the next second
                    Console.WriteLine($"turn {turns} : green cut short");
                    Button.Forget();
                    break;
                }

                Timing.DelayMilliseconds(10);
            }
        }

        Show(Light.Red);
    }
}
