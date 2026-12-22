// A traffic light for the Waveshare RP2350-Zero: two lanes, two countdown displays and a button, with no heap. It uses
// only what compiles on a chip without one: static methods, arrays kept in Main and passed down, a ref parameter,
// fixed text, a volatile static field and an interrupt. examples\rp2350zero-traffic-light-m3 is the same program
// written with classes, a list and an event, and prints exactly the same. It is examples\pico-traffic-light with the
// RP2350-Zero's pins.
//
// Two lanes take turns. In each turn the lane goes green (4 s), yellow (1 s), red (2 s, both lanes red), then
// waits 1 s more before the other lane's turn starts. The other lane stays red during the whole turn.
// Two 7-segment displays count down:
//   step display:  seconds left in the current step (green 4 3 2 1, yellow 1, red 2 1; blank during the pause)
//   turn display:  seconds left in the lane's whole turn (8 7 6 5 4 3 2 1)
// A press of the button on GPIO 26 (caught by an interrupt) ends the current green at once: the lane goes to yellow,
// and the turn display drops to what is left of the turn (yellow + red + pause = 4). A press during yellow or red
// doesn't count.
// Over the serial port (GPIO 0, 115200 baud), every second:
//   road : 1
//       green 4
//       ...
//       red 1
// and when the button cuts a green short:  lane : 1 interrupted, move to lane 2
//
// Wiring (each LED: GPIO -> 220 ohm resistor -> LED long leg (+); LED short leg (-) -> GND). The board's edge pins
// (GPIO 0-15, 26-29) do not reach: the lights are on the pads underneath, GPIO 17-22 (GPIO 16 is the WS2812's)
//   lane 1:        red GPIO 17, yellow GPIO 18, green GPIO 19
//   lane 2:        red GPIO 20, yellow GPIO 21, green GPIO 22
//   step display:  segments A..G on GPIO 2..8, COM to GND
//   turn display:  segments A..G on GPIO 9..15, COM to GND
//                  (each segment through a 220 ohm resistor; common-cathode displays: for common-anode ones set
//                  CommonAnode to true and connect COM to 3V3)
//   button:        between GPIO 26 and GND (the pad's pull-up; not to 3V3 against the pull-down, which an RP2350 A2
//                  cannot pull back down: erratum RP2350-E9)
//
// Build it with ChipSharp for the target "rp2350-zero" (it says "RAM ... of 520 KB" with no heap after it):
//
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Rp2350ZeroTrafficLight.dll -t rp2350-zero
//     chipsharp flash bin\Release\net10.0\Rp2350ZeroTrafficLight.dll -t rp2350-zero   # BOOT held while plugging in

using System;
using ChipSharp.Hardware;

const int Lane1Red = 17, Lane1Yellow = 18, Lane1Green = 19;
const int Lane2Red = 20, Lane2Yellow = 21, Lane2Green = 22;
const int Button = 26;
const bool CommonAnode = false;          // true for displays whose segments light when their pin is low

const int GreenSeconds = 4;
const int YellowSeconds = 1;
const int RedSeconds = 2;                // both lanes red
const int SwitchDelaySeconds = 1;        // the pause before the other lane goes green

int[] lights = { Lane1Red, Lane1Yellow, Lane1Green, Lane2Red, Lane2Yellow, Lane2Green };
int[] stepDisplay = { 2, 3, 4, 5, 6, 7, 8 };          // segments A..G
int[] turnDisplay = { 9, 10, 11, 12, 13, 14, 15 };    // segments A..G
// the segments' bits: A the top, B and C down the right, D the bottom, E and F up the left, G the middle
const int A = 1 << 0, B = 1 << 1, C = 1 << 2, D = 1 << 3, E = 1 << 4, F = 1 << 5, G = 1 << 6;
byte[] digits =
{
    // which segments each digit lights, 0 to 9
    A | B | C | D | E | F, B | C, A | B | D | E | G, A | B | C | D | G, B | C | F | G, A | C | D | F | G,
    A | C | D | E | F | G, A | B | C, A | B | C | D | E | F | G, A | B | C | D | F | G,
};

for (int i = 0; i < lights.Length; i++)
{
    Pin.Output(lights[i]);
}

for (int i = 0; i < 7; i++)
{
    Pin.Output(stepDisplay[i]);
    Pin.Output(turnDisplay[i]);
}

Pin.Input(Button, Pull.Up);            // the button to GND: high until pressed
Pin.WatchFalling(Button);                // a press runs Pressed() below

// both lanes start at red
Pin.Write(Lane1Red, true);
Pin.Write(Lane2Red, true);

while (true)
{
    Turn(1, Lane1Red, Lane1Yellow, Lane1Green, stepDisplay, turnDisplay, digits);
    Turn(2, Lane2Red, Lane2Yellow, Lane2Green, stepDisplay, turnDisplay, digits);
}

// One lane's turn: green, yellow, red, then the pause before the other lane. The other lane stays red throughout.
static void Turn(int lane, int red, int yellow, int green, int[] stepDisplay, int[] turnDisplay, byte[] digits)
{
    Console.WriteLine($"road : {lane}");
    int turnLeft = GreenSeconds + YellowSeconds + RedSeconds + SwitchDelaySeconds;

    cutShort = false;                    // a press before this green doesn't count
    Pin.Write(red, false);
    Pin.Write(green, true);
    bool wasCut = Step("green", GreenSeconds, true, ref turnLeft, stepDisplay, turnDisplay, digits);
    if (wasCut)
    {
        Console.WriteLine($"lane : {lane} interrupted, move to lane {(lane == 1 ? 2 : 1)}");

        // the turn goes on with what is left of it: yellow, red and the pause
        turnLeft = YellowSeconds + RedSeconds + SwitchDelaySeconds;
    }

    Pin.Write(green, false);
    Pin.Write(yellow, true);
    Step("yellow", YellowSeconds, false, ref turnLeft, stepDisplay, turnDisplay, digits);

    Pin.Write(yellow, false);
    Pin.Write(red, true);
    Step("red", RedSeconds, false, ref turnLeft, stepDisplay, turnDisplay, digits);

    // the pause has no step of its own: the step display goes blank, the turn display shows its last second
    Blank(stepDisplay);
    Show(turnLeft, turnDisplay, digits);
    Timing.Delay(TimeSpan.FromSeconds(SwitchDelaySeconds));
}

// Counts one step down, second by second, on the step display and over the serial port ("    green 4"), and the
// whole turn along with it on the turn display. A step that can be cut (green) ends at once when the button is
// pressed; it returns true then.
static bool Step(string name, int seconds, bool canBeCut, ref int turnLeft, int[] stepDisplay, int[] turnDisplay,
    byte[] digits)
{
    for (int left = seconds; left > 0; left--)
    {
        Console.WriteLine($"    {name} {left}");
        Show(left, stepDisplay, digits);
        Show(turnLeft, turnDisplay, digits);
        for (int waited = 0; waited < 1000; waited += 10)
        {
            if (canBeCut && cutShort)
            {
                return true;
            }

            Timing.DelayMilliseconds(10);
        }

        turnLeft--;
    }

    return false;
}

// Lights the segments of one digit (0 to 9) on a display.
static void Show(int digit, int[] display, byte[] digits)
{
    int pattern = digits[digit];
    for (int segment = 0; segment < 7; segment++)
    {
        bool on = ((pattern >> segment) & 1) != 0;
        Pin.Write(display[segment], on != CommonAnode);
    }
}

// Turns every segment of a display off.
static void Blank(int[] display)
{
    for (int segment = 0; segment < 7; segment++)
    {
        Pin.Write(display[segment], CommonAnode);
    }
}

partial class Program
{
    // set by the interrupt, read and cleared by the main loop, so it must be volatile
    static volatile bool cutShort;

    [Interrupt(Event.Pin)]
    static void Pressed()
    {
        cutShort = true;
    }
}
