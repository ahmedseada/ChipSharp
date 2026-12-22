// ESP32-C3 traffic light with an LCD: the final M3 style (examples\pico-traffic-light-m3) with a 16x2 character LCD on
// I2C that shows the lane and the time left. It is the Pico's PicoTrafficLightLcd program but for its heartbeat LED: the
// pin numbers, the I2C bus and this comment differ, and the board's own LED is the bus's SDA here (below), so the
// heartbeat, the timer event that blinks it, is left out.
//
//     +----------------+
//     |Road 1   turn 8s|      the lane, and the seconds left in its whole turn
//     |green         4s|      the step, and its seconds left ("switching" in the pause before the next lane)
//     +----------------+
//
// One set of three lights shows the active lane's light (green, yellow, red, like a real traffic light: red on top);
// the LCD and the console say which lane that is. The LCD shows the step's seconds, and one 7-segment display
// counts the whole turn down (8 7 6 5 4 3 2 1). The button cuts a green short; the console is the USB Serial/JTAG
// port (the board's one USB-C port). Without an LCD connected, Lcd.Open returns false and the traffic light runs
// without it. The LCD (Lcd) and the 7-segment display (SevenSegment: no digit table in this program) come from
// ChipSharp.Components, the parts you connect to a chip; Pin, Timing and I2c from ChipSharp.Hardware.
//
// Wiring on the ESP32-C3 SuperMini (pins labelled by their GPIO number). 13 pins are needed, every pin the board brings
// out, chosen so that nothing wired to them can change how the chip boots:
//   lights      red 0, yellow 1, green 3 (each LED's anode through 220 ohm, the cathode to GND): 0 and 1 are the 32 kHz
//               crystal pins, free as the board has none
//   button      between 2 and 3V3 (Pull.Down: the pin reads low until it is pressed): GPIO 2 is a strapping pin, which
//               a button to 3V3 leaves as the board holds it at reset unless it is pressed then (an LED to GND there
//               could hold it low)
//   LCD         I2C backpack at 39 on I2C bus 0: SDA to 8, SCL to 9 (the board's SDA and SCL in Arduino's pin map),
//               VCC to 5V (3V3 if the module works on it), GND to GND. Both are strapping pins, which the bus's pull-ups
//               hold high at reset, as booting the program needs; 8 is the board's LED too, which flickers as the bus
//               works, and 9 the BOOT button, not to be pressed while the program runs
//   7-segment   segments A to G on 4, 5, 6, 7, 10, 20 and 21 (common cathode, each segment through 220 ohm to the
//               pin): 4 to 7 are the JTAG pins MTMS, MTDI, MTCK and MTDO, free while JTAG is on USB (its default); 20
//               and 21 are UART0's RX and TX, which this program does not use (the console is the USB port)
//   left alone  18 and 19, the USB port (not on the board's pins)
// (On a real board, a 5 V LCD module may need 5 V for good contrast; its I2C lines must then not be pulled up to 5 V,
// as the C3's pins take at most 3.3 V.) Not yet tried on a real board.
//
// Build:     dotnet build -c Release
//            chipsharp build bin\Release\net10.0\Esp32c3LcdTrafficLight.dll -t esp32c3-supermini

using System;
using System.Collections.Generic;
using ChipSharp.Components;
using ChipSharp.Hardware;

List<Lane> lanes = [new(1), new(2)];

var signal = new Signal(red: 0, yellow: 1, green: 3);
var screen = new Screen(bus: 0, sda: 8, scl: 9, address: LcdAddress.Pcf8574);
var crossing = new Crossing(lanes, signal, turnDisplay: new(a: 4, b: 5, c: 6, d: 7, e: 10, f: 20, g: 21), screen);
crossing.Interrupted += (lane, next) =>
    Console.WriteLine($"lane : {lane.Number} interrupted, move to lane {next.Number}");

Button.Watch();
crossing.Run();

enum Light { Red, Yellow, Green }

// One step of a lane's turn: which light, for how long, and whether the button may cut it short.
readonly record struct Step(Light Light, int Seconds, bool CanBeCut = false)
{
    // "green", "yellow" or "red", as printed over the serial port and on the LCD
    public string Name => Light.ToString().ToLowerInvariant();
}

// A lane: its number is all it needs now that one signal shows whichever lane is active.
readonly record struct Lane(int Number);

// The three lights, shared by the lanes: they show the active lane's light.
sealed class Signal
{
    readonly (int Red, int Yellow, int Green) pins;

    public Signal(int red, int yellow, int green)
    {
        pins = (red, yellow, green);
        Pin.Output(red);
        Pin.Output(yellow);
        Pin.Output(green);
        Show(Light.Red);                 // it starts at red
    }

    public void Show(Light light)
    {
        var (red, yellow, green) = pins;
        Pin.Write(red, light == Light.Red);
        Pin.Write(yellow, light == Light.Yellow);
        Pin.Write(green, light == Light.Green);
    }
}

// The 16x2 LCD. A whole line is written only when it changes (a lane's turn, a step); each second only the digit
// changes, a single character, so updating the screen takes about a millisecond and the timing stays as it was.
sealed class Screen
{
    const int SecondsColumn = 14;        // "...8s": the digit in column 14, the "s" in column 15

    public Screen(int bus, int sda, int scl, LcdAddress address)
    {
        I2c.Open(bus, sda, scl, frequency: 100_000);
        Lcd.Open(bus, address);   // a 16x2; false when no LCD answers: the Lcd calls then do nothing
    }

    public void Road(int lane, int turnLeft) => Lcd.Line(0, $"Road {lane}   turn {turnLeft}s");

    public void Step(string name, int left) => Lcd.Line(1, $"{name,-14}{left}s");

    public void Switching() => Lcd.Line(1, "switching");

    public void Seconds(int left, int turnLeft)
    {
        Lcd.Write(SecondsColumn, 1, left);
        Lcd.Write(SecondsColumn, 0, turnLeft);
    }

    public void TurnSeconds(int turnLeft) => Lcd.Write(SecondsColumn, 0, turnLeft);
}

// The button on GPIO 2. Its interrupt only sets a flag: a handler must not wait, create objects or store them.
static class Button
{
    const int PinNumber = 2;

    // set by the interrupt, read and cleared by the main loop, so it must be volatile
    static volatile bool pressed;

    public static bool WasPressed => pressed;

    public static void Watch()
    {
        Pin.Input(PinNumber, Pull.Down);
        Pin.WatchRising(PinNumber);      // a press runs Pressed() below
    }

    public static void Forget() => pressed = false;

    [Interrupt(Event.Pin)]
    static void Pressed() => pressed = true;
}

// The lanes taking turns, with the signal, the turn's countdown display and the LCD.
sealed class Crossing(List<Lane> lanes, Signal signal, SevenSegment turnDisplay, Screen screen)
{
    const int SwitchDelaySeconds = 1;    // the pause before the other lane goes green

    static readonly Step[] Steps =
    [
        new(Light.Green, 4, CanBeCut: true),
        new(Light.Yellow, 1),
        new(Light.Red, 2),               // both lanes red
    ];

    int turnLeft;                        // seconds left in the current lane's whole turn

    // Raised when the button cuts a green short: the lane, and the lane whose turn comes next.
    public event Action<Lane, Lane>? Interrupted;

    public void Run()
    {
        while (true)
        {
            foreach (var (lane, next) in Turns())
            {
                Turn(lane, next);
            }
        }
    }

    // Each lane in order, with the lane whose turn comes after it.
    IEnumerable<(Lane Lane, Lane Next)> Turns()
    {
        for (int i = 0; i < lanes.Count; i++)
        {
            yield return (lanes[i], lanes[(i + 1) % lanes.Count]);
        }
    }

    // One lane's turn: its steps on the signal, then the pause before the next lane (the signal stays red).
    void Turn(Lane lane, Lane next)
    {
        Console.WriteLine($"road : {lane.Number}");
        turnLeft = SecondsFrom(0) + SwitchDelaySeconds;
        screen.Road(lane.Number, turnLeft);
        Button.Forget();                 // a press before this green doesn't count

        for (int i = 0; i < Steps.Length; i++)
        {
            var step = Steps[i];
            signal.Show(step.Light);
            screen.Step(step.Name, step.Seconds);
            if (CountDown(step))
            {
                Interrupted?.Invoke(lane, next);
                turnLeft = SecondsFrom(i + 1) + SwitchDelaySeconds;   // the turn goes on with what is left of it
            }
        }

        // the pause has no step of its own: the LCD says "switching", the turn display shows its last second
        turnDisplay.Show(turnLeft);
        screen.Switching();
        screen.TurnSeconds(turnLeft);
        Timing.Delay(TimeSpan.FromSeconds(SwitchDelaySeconds));
    }

    // Counts one step down, second by second, on the LCD, the turn display and over the serial port. Returns true when
    // the button cut it short.
    bool CountDown(Step step)
    {
        for (int left = step.Seconds; left > 0; left--)
        {
            Console.WriteLine($"    {step.Name} {left}");
            turnDisplay.Show(turnLeft);
            screen.Seconds(left, turnLeft);
            for (int waited = 0; waited < 1000; waited += 10)
            {
                if (step.CanBeCut && Button.WasPressed)
                {
                    return true;
                }

                Timing.DelayMilliseconds(10);
            }

            turnLeft--;
        }

        return false;
    }

    // The seconds of the steps from the given one to the last.
    static int SecondsFrom(int first)
    {
        int seconds = 0;
        foreach (var step in Steps.AsSpan(first))
        {
            seconds += step.Seconds;
        }

        return seconds;
    }
}
