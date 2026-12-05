// A command prompt on the ESP32-C3 SuperMini's USB console, M3 style: type a command and press Enter.
//
//     on          switches the LED on
//     off         switches it off
//     blink 200   blinks it, half a period of 200 ms (from the timer event, while the prompt waits for the next line)
//     status      says what the LED does, and how many commands have come
//     anything else is answered with what was typed
//
// The console is the chip's own USB Serial/JTAG port, the board's one USB-C port: it shows
// up as a serial port (COM6, /dev/ttyACM0), and any terminal opened on it shows what the program prints and sends what
// is typed (the baud rate does not matter). Console.ReadLine waits for a line that ends with Enter and returns it
// without its end. What is typed is not echoed back: turn on your terminal's local echo to see it. The lines are
// strings and the commands a Dictionary of methods, so this program uses the heap (the C3 has 256 KB of it).
//
// Nothing needs wiring: the LED is the board's own, on GPIO 8 (the board file's "LED"), lit when the pin is low: "on"
// drives the pin low and "off" high (BlinkingLed's litWhenLow). Not yet tried on a real board.
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32c3Serial.dll -t esp32c3-supermini
// Flash:     chipsharp flash bin\Release\net10.0\Esp32c3Serial.dll -t esp32c3-supermini (see README.md)

using System;
using System.Collections.Generic;
using ChipSharp.Hardware;

var led = new BlinkingLed(pin: 8, litWhenLow: true);
var prompt = new Prompt(new Dictionary<string, Action<string>>
{
    ["on"] = _ => { led.Set(true); Console.WriteLine("LED on"); },
    ["off"] = _ => { led.Set(false); Console.WriteLine("LED off"); },
    ["blink"] = argument =>
    {
        if (int.TryParse(argument, out var milliseconds) && milliseconds > 0)
        {
            led.Blink(milliseconds);
            Console.WriteLine($"LED blinking every {milliseconds} ms");
        }
        else
        {
            Console.WriteLine("blink needs a number of milliseconds: blink 200");
        }
    },
    ["status"] = _ => Console.WriteLine($"LED {led.State}, {Prompt.Commands} commands"),
});

Console.WriteLine("ChipSharp on an ESP32-C3. Commands: on, off, blink <ms>, status");
prompt.Run();

// The LED, which the timer event may be blinking.
static class LedPin
{
    // the pin and what the timer event does, set by BlinkingLed: the event is a static method
    public static volatile int Number;
    public static volatile bool Blinking;

    [Interrupt(Event.Timer)]
    static void Tick() => Pin.Toggle(Number);
}

sealed class BlinkingLed
{
    // the level that lights the LED is low (the SuperMini's, between 3V3 and the pin) or high
    readonly bool litWhenLow;

    public BlinkingLed(int pin, bool litWhenLow)
    {
        this.litWhenLow = litWhenLow;
        LedPin.Number = pin;
        Pin.Write(pin, litWhenLow);   // off from the start: a Write before Output sets the level it starts at
        Pin.Output(pin);
    }

    public string State => LedPin.Blinking ? "blinking" : Pin.Read(LedPin.Number) != litWhenLow ? "on" : "off";

    public void Set(bool on)
    {
        Stop();
        Pin.Write(LedPin.Number, on != litWhenLow);
    }

    public void Blink(int halfPeriodMilliseconds)
    {
        LedPin.Blinking = true;
        Timing.EveryMilliseconds(halfPeriodMilliseconds);   // Tick runs every half period, from now
    }

    void Stop()
    {
        if (LedPin.Blinking)
        {
            Timing.Stop();
            LedPin.Blinking = false;
        }
    }
}

// Reads lines, splits each into a command and its argument and runs the method the command names.
sealed class Prompt
{
    readonly Dictionary<string, Action<string>> commands;

    public Prompt(Dictionary<string, Action<string>> commands) => this.commands = commands;

    public static int Commands { get; private set; }

    public void Run()
    {
        while (true)
        {
            Console.Write("> ");
            var line = Console.ReadLine()!.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            Commands++;
            var space = line.IndexOf(' ');
            var name = space < 0 ? line : line.Substring(0, space);
            var argument = space < 0 ? "" : line.Substring(space + 1).Trim();
            if (commands.TryGetValue(name, out var command))
            {
                command(argument);
            }
            else
            {
                Console.WriteLine($"you said: {line}");
            }
        }
    }
}
