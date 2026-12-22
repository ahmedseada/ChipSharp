using System;
using System.Diagnostics;
using ChipSharp.Hardware;

Pwm.Output(PwmPin, 1000);
Pwm.PulseMicroseconds(PwmPin, 600);
Timing.DelayMilliseconds(20);
Pwm.PulseMicroseconds(PwmPin, 2000);
Timing.DelayMilliseconds(10);
var values = new int[2];
values[Program.Index] = 1;
Timing.DelayMilliseconds(20);

partial class Program
{
    internal const int Output = 29, Second = 30, Pass = 31, Fail = 21, Input = 28;
    internal const int AdcPin = 0;
    internal const int PwmPin = 8;
    internal const int UartTx = 9, UartRx = 10;
    internal const int Sda = 23, Scl = 22;
    internal const int Sck = 5, Mosi = 7, Miso = 6;

    static int Index = 2;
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