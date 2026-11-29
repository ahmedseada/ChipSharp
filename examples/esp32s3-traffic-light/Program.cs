// A traffic light on the ESP32-S3-DevKitC-1: red, yellow and green LEDs, a pedestrian button and a heartbeat LED, with
// no heap.
//
// It is the CH32V003's and the STM8S103's traffic light (examples\ch32v003-traffic-light) without the 7-segment display:
// LEDs only, as examples\esp32-traffic-light is on the ESP32. It prints exactly what the Pico's, the Uno's, the STM8's,
// the CH32V003's and the ESP32-C5's LCD traffic lights print, line for line. It is written as the heap-free Pico traffic
// light is (examples\pico-traffic-light): the steps of a turn are calls rather than a table, the pins are constants, and
// the signal is static.
//
// Two lanes take turns. In each turn the active lane goes green (4 s), yellow (1 s), red (2 s), then waits 1 s more
// before the other lane's turn; one set of three lights shows the active lane's light, and the console says which lane
// that is. A press of the button (a pedestrian asking to cross) ends the current green at once: the lane goes to
// yellow, and the turn goes on with what is left of it. The heartbeat LED blinks once a second from the timer event,
// whatever the main loop is doing. On the console (both Micro-USB ports: "USB", the chip's USB Serial/JTAG, and "UART",
// UART0 at 115200 baud), every second:
//   road : 1
//       green 4
//       green 3
//       ...
// and when the button cuts a green short:  lane : 1 interrupted, move to lane 2
//
// Wiring (the board's labels; README.md has it pin by pin):
//   the lights:      red GPIO 4 ("4"), yellow GPIO 5 ("5"), green GPIO 6 ("6"), side by side on the header with "RST"
//                    (each LED: the pin -> 220 ohm resistor -> LED + ; LED - -> GND)
//   the heartbeat:   an LED on GPIO 7 ("7"), the same way (the board's own LED is an RGB LED, not a pin to switch)
//   the button:      between GPIO 9 ("9") and GND (Pull.Up: the pin's own pull-up holds it high until it is pressed)
// These are pins nothing else on the board needs: not the strapping pins (0, 3, 45, 46), USB (19, 20), the console's
// UART0 (43, 44), the module's flash or PSRAM (26-37), JTAG (39-42) or the RGB LED (38, or 48 on a v1.0 board).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32s3TrafficLight.dll -t esp32s3-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32s3TrafficLight.dll -t esp32s3-devkitc (see README.md)
// Simulate (the button pressed at 2.5 s, during lane 1's green):
//   chipsim esp32s3 chipsharp-output\esp32s3-devkitc\Esp32s3TrafficLight.rom.bin --ms 15500 --input GPIO9=low@2500ms --input GPIO9=high@2700ms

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
    const int Red = 4, Yellow = 5, Green = 6;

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
// shows on a real board that the program runs and the timer keeps time.
static class Heartbeat
{
    const int Led = 7;

    public static void Start()
    {
        Pin.Output(Led);
        Timing.EveryMilliseconds(500);   // Tick runs every 500 ms from now on (SYSTIMER's alarm 1)
    }

    [Interrupt(Event.Timer)]
    static void Tick() => Pin.Toggle(Led);
}

// The button on GPIO 9, to GND. Its interrupt only sets a flag: a handler must not wait, create objects or store them.
static class Button
{
    const int PinNumber = 9;

    // set by the interrupt, read and cleared by the main loop, so it must be volatile
    static volatile bool pressed;

    public static bool WasPressed => pressed;

    public static void Watch()
    {
        Pin.Input(PinNumber, Pull.Up);   // high, through the pin's pull-up, until pressed
        Pin.WatchFalling(PinNumber);     // a press (GPIO 9 to GND) runs Pressed() below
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

    // "green", "yellow" or "red": literals, fixed text in SRAM, so no string is made
    static string Name(Light light) => light switch
    {
        Light.Green => "green",
        Light.Yellow => "yellow",
        _ => "red",
    };
}
