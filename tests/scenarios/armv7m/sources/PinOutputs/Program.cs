using System;
using System.Diagnostics;
using ChipSharp.Hardware;

Pin.Output(Output);
Pin.Output(Second);
Timing.DelayMicroseconds(200);
Pin.Write(Output, true);
Pin.Toggle(Second);
Timing.DelayMicroseconds(200);
Pin.Toggle(Output);
Pin.Write(Second, true);
Timing.DelayMicroseconds(200);
Pin.Write(Output, true);
Pin.Write(Second, false);
Pin.Output(Program.None);
Pin.Toggle(Program.None);
Pin.Write(Program.None, true);

partial class Program
{
    internal const int Output = 29, Second = 30, Pass = 31, Fail = 21, Input = 28;
    internal const int AdcPin = 0;
    internal const int PwmPin = 8;
    internal const int UartTx = 9, UartRx = 10;
    internal const int Sda = 23, Scl = 22;
    internal const int Sck = 5, Mosi = 7, Miso = 6;

    static int None = -1;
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