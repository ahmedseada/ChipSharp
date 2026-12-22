using System;
using System.Diagnostics;
using ChipSharp.Hardware;

Check.Start();
Uart.Open(0, UartTx, UartRx, 9600);
Uart.Write(0, Program.Ready);
while (Uart.Available(0) < 3)
{
}

Span<byte> received = stackalloc byte[4];
var count = Uart.Read(0, received);
for (var i = 0; i < count; i++)
{
    Uart.WriteByte(0, (byte)(received[i] + 1));
}

Check.That(count == 3);
Check.That(Uart.ReadByte(0) == -1 && Uart.Available(0) == 0);

partial class Program
{
    internal const int Output = 29, Second = 30, Pass = 31, Fail = 21, Input = 28;
    internal const int AdcPin = 0;
    internal const int PwmPin = 8;
    internal const int UartTx = 9, UartRx = 10;
    internal const int Sda = 23, Scl = 22;
    internal const int Sck = 5, Mosi = 7, Miso = 6;

    static ReadOnlySpan<byte> Ready => [(byte)'o', (byte)'k', (byte)'\n'];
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