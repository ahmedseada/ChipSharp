using System;
using System.Diagnostics;
using ChipSharp.Hardware;

Pin.Output(Output);
Pin.Input(Input);
Pin.WatchRising(Input);
Timing.DelayMilliseconds(35);
Pin.WatchFalling(Input);
Timing.DelayMilliseconds(20);
Pin.Watch(Input);
Timing.DelayMilliseconds(15);
Pin.Unwatch(Input);
Timing.DelayMilliseconds(20);

partial class Program
{
    internal const int Output = 29, Second = 30, Pass = 31, Fail = 21, Input = 28;
    internal const int AdcPin = 0;
    internal const int PwmPin = 8;
    internal const int UartTx = 9, UartRx = 10;
    internal const int Sda = 23, Scl = 22;
    internal const int Sck = 5, Mosi = 7, Miso = 6;

    [Interrupt(Event.Pin)]
    static void Changed() => Pin.Toggle(Output);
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