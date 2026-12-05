// A traffic light for the nRF52840 SuperMini that shows what its heap is for: a record struct for each lane, a class
// for each signal, an iterator for the steps of a turn, a List of lanes, strings, and a button whose interrupt cuts a
// green short. It is examples\bluepill-classes with the SuperMini's pins: the heap's 224 KB hold it with room to spare.
//
// Two lanes take turns. In each turn the lane goes green (4 s), yellow (1 s), red (2 s, both lanes red). The console
// (UARTE0, P0.06 at 115200 baud, through a USB-UART adapter) says each second what the turn is and what the signal
//   shows: turn 1   signal: green 4
//   turn 1   signal: green 3
//   turn 1   signal: yellow 1
//   turn 1   signal: red 2
//   turn 1 : green cut short
//   turn 2   signal: green 4
// A press of the button (an interrupt that only sets a flag) ends the current green at once.
//
// Wiring (the board's pins, the Pro Micro's names in brackets; each LED's anode to its pin through a resistor of
// 220 ohm, its cathode to GND):
//   lane 1: red P0.24 (D5), yellow P1.00 (D6), green P0.11 (D7)
//   lane 2: red P1.04 (D8), yellow P1.06 (D9), green P1.11 (D14)
//   the button: between P0.22 (D4) and GND
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Nrf52840Classes.dll -t nrf52840-supermini
// Flash:     chipsharp flash bin\Release\net10.0\Nrf52840Classes.dll -t nrf52840-supermini (see README.md)

using System;
using System.Collections.Generic;
using ChipSharp.Hardware;

var lanes = new List<Lane>
{
    new Lane(1, Red: 24, Yellow: 32, Green: 11),   // P0.24, P1.00, P0.11
    new Lane(2, Red: 36, Yellow: 38, Green: 43),   // P1.04, P1.06, P1.11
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

// The button on P0.22. Its interrupt only sets a flag: a handler must not wait, create objects or store them.
static class Button
{
    const int PinNumber = 22;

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
