// Blinks the Black Pill's LED from a timer interrupt, while Main prints how long the program has run.
//
// Timing.EveryMilliseconds starts the timer; from then on the chip runs the [Interrupt(Event.Timer)] method every
// 500 ms, whatever Main is doing: here, Main prints once a second. The uptime comes from the clock the chip keeps
// (SysTick, which counts the core's 96 MHz; the timer event is TIM5's compare): a Stopwatch started when the program
// starts, DateTime.Now (1 January 2000 at start-up, as no Clock.Start sets another date), and the timer event's own
// count of its ticks.
//
// The LED is the board's blue one, on PC13 (lit while low). The text goes to the console, USART1 at 115200 baud on PA9
// (TX): the Black Pill's USB-C port is the chip's own USB, not a serial port, so wire a USB-UART adapter's RX to A9 and
// its GND to GND (see README.md).
//
// Build (after dotnet build -c Release of the repository), in this folder:
//   dotnet build -c Release
//   ..\..\src\ChipSharp.Cli\bin\Release\net10.0\chipsharp.exe build bin\Release\net10.0\BlackPillTimerBlink.dll -t blackpill-f411
// Flash:     chipsharp flash bin\Release\net10.0\BlackPillTimerBlink.dll -t blackpill-f411 (see README.md)

using System;
using System.Diagnostics;
using ChipSharp.Hardware;

var watch = Stopwatch.StartNew();
var started = DateTime.Now;

Pin.Output(Program.Led);
Timing.EveryMilliseconds(500);  // Toggle runs 500 ms from now, and every 500 ms after that
Console.WriteLine("ChipSharp on a Black Pill: the LED blinks from the timer event");
while (true)
{
    Timing.DelayMilliseconds(1000);
    var seconds = (int)watch.Elapsed.TotalSeconds;
    var now = DateTime.Now - started;
    Console.WriteLine($"uptime {seconds} s (Stopwatch), {(int)now.TotalSeconds} s (DateTime), {Program.ticks} toggles");
}

partial class Program
{
    public const int Led = 45;   // PC13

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
