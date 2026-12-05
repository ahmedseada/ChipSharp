// A command prompt on the WEMOS D1 Mini's console, M3 style: type a command and press Enter.
//
//     on          sets the LED's pin high (the D1 Mini's LED is lit when its pin is low: "on" darkens it)
//     off         sets it low
//     blink 200   blinks it, half a period of 200 ms (from the timer event, while the prompt waits for the next line)
//     status      says what the pin does, and how many commands have come
//     anything else is answered with what was typed
//
// The console is UART0 (GPIO1 TX, GPIO3 RX), which the board's CH340 bridge puts on its USB port: it shows up as a serial
// port (COM7, /dev/ttyUSB0); open it in a terminal at 115200 baud, 8 data bits, no parity, 1 stop bit, and the terminal
// shows what the program prints and sends what is typed (the chip's ROM writes a line of its own at 74880 baud first,
// which shows as a few odd characters). Console.ReadLine waits for a line that ends with Enter and returns it without its
// end. What is typed is not echoed back: turn on your terminal's local echo to see it. The lines are strings and the
// commands a Dictionary of methods, so this program uses the heap (the ESP8266 has 56 KB of it).
//
// The LED is the board's own, on D4 (GPIO2). Nothing to wire.
//
// Not yet tried on a real board: built and run in ChipSharp's simulator only (see README.md).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\D1MiniSerial.dll -t d1-mini
// Flash:     chipsharp flash bin\Release\net10.0\D1MiniSerial.dll -t d1-mini (see README.md)
// Simulate:  chipsim esp8266 chipsharp-output\d1-mini\D1MiniSerial.bin --ms 1000 --send "on\n@100ms" --send "blink 200\n@200ms" --send "status\n@500ms" --send "off\n@600ms" --send "hello world\n@700ms" --send "status\n@800ms"

using System;
using System.Collections.Generic;
using ChipSharp.Hardware;

var led = new BlinkingLed(pin: 2);   // D4, the board's LED (lit when low: "on" here is the pin high, so the LED is dark)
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

Console.WriteLine("ChipSharp on an ESP8266. Commands: on, off, blink <ms>, status");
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
    public BlinkingLed(int pin)
    {
        LedPin.Number = pin;
        Pin.Output(pin);
    }

    public string State => LedPin.Blinking ? "blinking" : Pin.Read(LedPin.Number) ? "on" : "off";

    public void Set(bool on)
    {
        Stop();
        Pin.Write(LedPin.Number, on);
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
