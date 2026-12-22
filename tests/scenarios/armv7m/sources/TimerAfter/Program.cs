using System;
using System.Diagnostics;
using ChipSharp.Hardware;

Pin.Output(Output);
Timing.AfterMilliseconds(3);
while (ticks < 1)
{
}

Timing.DelayMilliseconds(10);
Timing.EveryMicroseconds(800);
while (ticks < 4)
{
}

Timing.Stop();
Timing.AfterMicroseconds(1500);
while (ticks < 5)
{
}

Timing.DelayMilliseconds(5);

partial class Program
{
    internal const int Output = 29, Second = 30, Pass = 31, Fail = 21, Input = 28;
    internal const int AdcPin = 0;
    internal const int PwmPin = 8;
    internal const int UartTx = 9, UartRx = 10;
    internal const int Sda = 23, Scl = 22;
    internal const int Sck = 5, Mosi = 7, Miso = 6;

    static volatile int ticks;

    [Interrupt(Event.Timer)]
    static void Tick()
    {
        ticks++;
        Pin.Toggle(Output);
    }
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