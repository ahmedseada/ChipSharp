using System;
using System.Diagnostics;
using ChipSharp.Hardware;

Uart.Open(0, UartTx, UartRx, 9600);
Uart.Watch(0);
while (received < 3)
{
}

Uart.Unwatch(0);

partial class Program
{
    internal const int Output = 29, Second = 30, Pass = 31, Fail = 21, Input = 28;
    internal const int AdcPin = 0;
    internal const int PwmPin = 8;
    internal const int UartTx = 9, UartRx = 10;
    internal const int Sda = 23, Scl = 22;
    internal const int Sck = 5, Mosi = 7, Miso = 6;

    static volatile int received;

    [Interrupt(Event.Uart)]
    static void Arrived()
    {
        var next = Uart.ReadByte(0);
        while (next >= 0)
        {
            Uart.WriteByte(0, (byte)(next + 1));
            received++;
            next = Uart.ReadByte(0);
        }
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