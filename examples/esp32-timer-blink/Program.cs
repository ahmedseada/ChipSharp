// Blinks an LED on the ESP32-DevKitC from a timer interrupt, while Main prints how long the program has run.
//
// Timing.EveryMilliseconds starts the timer; from then on the chip runs the [Interrupt(Event.Timer)] method every
// 500 ms, whatever Main is doing: here, Main prints once a second. The uptime comes from the clock the chip keeps (timer
// group 0's 64-bit timer 0, which counts 8 ticks a microsecond from start-up; the timer event is its timer 1): a
// Stopwatch started when the program starts, and DateTime.Now (1 January 2000 at start-up, as no Clock.Start sets
// another date), and the timer event's own count of its ticks.
//
// Wiring (the board's labels): GPIO 23 ("23") to the LED's anode through a resistor of 220 ohm, the LED's cathode to "GND".
// The text goes to the console, UART0, on the board's USB port (its USB-to-UART bridge: open its serial port in any
// terminal at 115200 baud).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\Esp32TimerBlink.dll -t esp32-devkitc
// Flash:     chipsharp flash bin\Release\net10.0\Esp32TimerBlink.dll -t esp32-devkitc (see README.md)
// Simulate:  chipsim esp32 chipsharp-output\esp32-devkitc\Esp32TimerBlink.rom.bin --ms 3500

using System;
using System.Diagnostics;
using ChipSharp.Hardware;

var watch = Stopwatch.StartNew();
var started = DateTime.Now;

Pin.Output(Program.Led);
Timing.EveryMilliseconds(500);  // Toggle runs 500 ms from now, and every 500 ms after that
Console.WriteLine("ChipSharp on an ESP32: the LED blinks from the timer event");
while (true)
{
    Timing.DelayMilliseconds(1000);
    var seconds = (int)watch.Elapsed.TotalSeconds;
    var now = DateTime.Now - started;
    Console.WriteLine($"uptime {seconds} s (Stopwatch), {(int)now.TotalSeconds} s (DateTime), {Program.ticks} toggles");
}

partial class Program
{
    public const int Led = 23;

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
