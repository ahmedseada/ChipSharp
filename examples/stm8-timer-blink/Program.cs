// Blinks the blue STM8S103F3P6 board's LED from a timer interrupt, while Main prints how many times it has changed.
//
// Timing.EveryMilliseconds starts the timer event (TIM1's compare 1 on the STM8S103); from then on the chip runs the
// [Interrupt(Event.Timer)] method every 500 ms, whatever Main is doing: here, Main waits a second at a time and prints
// the count the interrupt keeps. The event comes at the clock's microsecond, and never drifts: the delays and the event
// share the clock TIM1 counts.
//
// Wiring: nothing, the LED is the board's own on PB5 (lit while PB5 is low). The text goes to UART1's TX, PD5, at
// 115200 baud: a USB-UART adapter's RX on PD5 (and GND to GND) shows it.
//
// Build and flash it as examples/stm8-blink says, with Stm8TimerBlink.dll:
//     dotnet build -c Release
//     chipsharp build bin\Release\net10.0\Stm8TimerBlink.dll -t stm8s103-board
//     chipsharp flash bin\Release\net10.0\Stm8TimerBlink.dll -t stm8s103-board
// Without a board, chipsim prints PB5's changes and the lines:
//     chipsim stm8s103 chipsharp-output\stm8s103-board\Stm8TimerBlink.hex --ms 2600

using System;
using ChipSharp.Hardware;

Pin.Output(Program.Led);
Timing.EveryMilliseconds(500);  // Toggle runs 500 ms from now, and every 500 ms after that
Console.WriteLine("ChipSharp on an STM8S103 board: the LED blinks from the timer event");
var seconds = 0;
while (true)
{
    Timing.DelayMilliseconds(1000);
    seconds++;
    Console.WriteLine($"{seconds} s, {Program.ticks} toggles");
}

partial class Program
{
    public const int Led = 13;  // PB5, the board's LED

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
