// A traffic light on the nRF52840 SuperMini: red, yellow and green LEDs, a pedestrian button and the board's LED as a
// heartbeat, with no heap.
//
// It is examples\bluepill-traffic-light with the SuperMini's pins, and prints exactly what the Pico's, the Uno's, the
// STM8's, the CH32V003's, the ESP32's and the Blue Pill's traffic lights print, line for line. Two lanes take turns. In
// each turn the active lane goes green (4 s), yellow (1 s), red (2 s), then waits 1 s more before the other lane's
// turn; one set of three lights shows the active lane's light, and the console says which lane that is. A press of the
// button (a pedestrian asking to cross) ends the current green at once: the lane goes to yellow, and the turn goes on
// with what is left of it. The heartbeat (the board's LED, P0.15) blinks once a second from the timer event, whatever
// the main loop is doing. On the console (UARTE0, P0.06 at 115200 baud, through a USB-UART adapter), every second:
//   road : 1
//       green 4
//       green 3
//       ...
// and when the button cuts a green short:  lane : 1 interrupted, move to lane 2
//
// Wiring (the board's pins, the Pro Micro's names in brackets; README.md has it pin by pin):
//   the lights:      red P0.24 (D5), yellow P1.00 (D6), green P0.11 (D7), side by side on the header (each LED: the
//                    pin -> 220 ohm resistor -> LED + ; LED - -> GND)
//   the button:      between P0.22 (D4) and GND (Pull.Up: the pin's own pull-up holds it high until it is pressed)
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   chipsharp build bin\Release\net10.0\Nrf52840TrafficLight.dll -t nrf52840-supermini
// Flash:     chipsharp flash bin\Release\net10.0\Nrf52840TrafficLight.dll -t nrf52840-supermini (see README.md)

using System;
using ChipSharp.Hardware;

Signal.Start();
Heartbeat.Start();
Button.Watch();
while (true)
{
    Crossing.Turn(lane: 1, next: 2);
    Crossing.Turn(lane: 2, next: 1);
}

enum Light { Red, Yellow, Green }

// The three lights, shared by the lanes: they show the active lane's light.
static class Signal
{
    const int Red = 24, Yellow = 32, Green = 11;   // P0.24, P1.00, P0.11

    public static void Start()
    {
        Pin.Output(Red);
        Pin.Output(Yellow);
        Pin.Output(Green);
        Show(Light.Red);                 // it starts at red
    }

    public static void Show(Light light)
    {
        Pin.Write(Red, light == Light.Red);
        Pin.Write(Yellow, light == Light.Yellow);
        Pin.Write(Green, light == Light.Green);
    }
}

// An LED toggled by the timer event every half second: it blinks once a second whatever the main loop is doing, which
// shows on a real board that the program runs and the timer keeps time. The board's own LED, on P0.15.
static class Heartbeat
{
    const int Led = 15;

    public static void Start()
    {
        Pin.Output(Led);
        Timing.EveryMilliseconds(500);   // Tick runs every 500 ms from now on (TIMER1's compare)
    }

    [Interrupt(Event.Timer)]
    static void Tick() => Pin.Toggle(Led);
}

// The button on P0.22, to GND. Its interrupt only sets a flag: a handler must not wait, create objects or store them.
static class Button
{
    const int PinNumber = 22;

    // set by the interrupt, read and cleared by the main loop, so it must be volatile
    static volatile bool pressed;

    public static bool WasPressed => pressed;

    public static void Watch()
    {
        Pin.Input(PinNumber, Pull.Up);   // high, through the pin's pull-up, until pressed
        Pin.WatchFalling(PinNumber);     // a press (P0.22 to GND) runs Pressed() below
    }

    public static void Forget() => pressed = false;

    [Interrupt(Event.Pin)]
    static void Pressed() => pressed = true;
}

// A lane's turn on the signal, counted down on the console.
static class Crossing
{
    const int GreenSeconds = 4;
    const int YellowSeconds = 1;
    const int RedSeconds = 2;            // both lanes red
    const int SwitchDelaySeconds = 1;    // the pause before the other lane goes green

    // One lane's turn: green, yellow, red, then the pause before the next lane (the signal stays red).
    public static void Turn(int lane, int next)
    {
        Console.WriteLine($"road : {lane}");
        Button.Forget();                 // a press before this green doesn't count

        Signal.Show(Light.Green);
        if (CountDown(Light.Green, GreenSeconds, canBeCut: true))
        {
            Console.WriteLine($"lane : {lane} interrupted, move to lane {next}");
        }

        Signal.Show(Light.Yellow);
        CountDown(Light.Yellow, YellowSeconds, canBeCut: false);
        Signal.Show(Light.Red);
        CountDown(Light.Red, RedSeconds, canBeCut: false);
        Timing.DelayMilliseconds(SwitchDelaySeconds * 1000);
    }

    // Counts one step down, second by second, on the console ("    green 4"). Returns true when the button cut it short
    // (only a green can be).
    static bool CountDown(Light light, int seconds, bool canBeCut)
    {
        for (int left = seconds; left > 0; left--)
        {
            Console.WriteLine($"    {Name(light)} {left}");
            for (int waited = 0; waited < 1000; waited += 10)
            {
                if (canBeCut && Button.WasPressed)
                {
                    return true;
                }

                Timing.DelayMilliseconds(10);
            }
        }

        return false;
    }

    // "green", "yellow" or "red": literals, fixed text in flash, so no string is made
    static string Name(Light light) => light switch
    {
        Light.Green => "green",
        Light.Yellow => "yellow",
        _ => "red",
    };
}
