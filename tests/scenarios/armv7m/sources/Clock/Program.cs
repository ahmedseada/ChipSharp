using System;
using System.Diagnostics;
using ChipSharp.Hardware;

Check.Start();
Pin.Output(Output);
var start = Stopwatch.GetTimestamp();
for (var i = 1; i <= 4; i++)
{
    while (Stopwatch.GetElapsedTime(start).Ticks < i * 50_000L)
    {
    }

    Pin.Toggle(Output);
}

Check.That(Stopwatch.Frequency == 1_000_000);
var milliseconds = Environment.TickCount64;
Timing.DelayMilliseconds(10);
var passed = Environment.TickCount64 - milliseconds;
Check.That(passed >= 10 && passed <= 11);
Clock.Start(new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc));
Timing.DelayMilliseconds(15);
var now = DateTime.UtcNow;
Check.That(now.Year == 2026 && now.Month == 11 && now.Day == 28 && now.Hour == 12 && now.Minute == 0
    && now.Second == 0);
Check.That(now.Millisecond >= 15 && now.Millisecond <= 16);

partial class Program
{
    internal const int Output = 29, Second = 30, Pass = 31, Fail = 21, Input = 28;
    internal const int AdcPin = 0;
    internal const int PwmPin = 8;
    internal const int UartTx = 9, UartRx = 10;
    internal const int Sda = 23, Scl = 22;
    internal const int Sck = 5, Mosi = 7, Miso = 6;


}

static class Check
{
    public static void Start()
    {
        Pin.Output(Program.Pass);
        Pin.Output(Program.Fail);
    }

    public static void That(bool holds) => Pin.Toggle(holds ? Program.Pass : Program.Fail);
}