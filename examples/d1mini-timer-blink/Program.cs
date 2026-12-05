// Blinks the WEMOS D1 Mini's LED from a timer interrupt, while Main prints how long the program has run.
//
// Timing.EveryMilliseconds starts the timer; from then on the chip runs the [Interrupt(Event.Timer)] method every
// 500 ms, whatever Main is doing: here, Main prints once a second. The uptime comes from the clock the chip keeps (the
// core's own cycle count, CCOUNT, at 52 MHz, made 64 bits; the timer event comes at its times): a Stopwatch started when
// the program starts, and DateTime.Now (1 January 2000 at start-up, as no Clock.Start sets another date), and the timer
// event's own count of its ticks.
//
// The LED is the board's own, on D4 (GPIO2), lit when low. The text goes to the console, UART0, on the board's USB port
// (its CH340 bridge: open its serial port in any terminal at 115200 baud; the chip's ROM writes a line of its own at
// 74880 baud first, which shows as a few odd characters).
//
// Not yet tried on a real board: built and run in ChipSharp's simulator only (see README.md).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\D1MiniTimerBlink.dll -t d1-mini
// Flash:     chipsharp flash bin\Release\net10.0\D1MiniTimerBlink.dll -t d1-mini (see README.md)
// Simulate:  chipsim esp8266 chipsharp-output\d1-mini\D1MiniTimerBlink.bin --ms 3500

using System;
using System.Diagnostics;
using ChipSharp.Hardware;

var watch = Stopwatch.StartNew();
var started = DateTime.Now;

Pin.Output(Program.Led);
Timing.EveryMilliseconds(500);  // Toggle runs 500 ms from now, and every 500 ms after that
Console.WriteLine("ChipSharp on an ESP8266: the LED blinks from the timer event");
while (true)
{
    Timing.DelayMilliseconds(1000);
    var seconds = (int)watch.Elapsed.TotalSeconds;
    var now = DateTime.Now - started;
    Console.WriteLine($"uptime {seconds} s (Stopwatch), {(int)now.TotalSeconds} s (DateTime), {Program.ticks} toggles");
}

partial class Program
{
    public const int Led = 2;   // D4, the board's LED

    // counted by the interrupt, read by Main
    public static volatile int ticks;

    // Nothing in the program calls it: the chip does, when the timer fires.
    [Interrupt(Event.Timer)]
    static void Toggle()
    {
        ticks++;
        Pin.Toggle(Led);
    }
}
