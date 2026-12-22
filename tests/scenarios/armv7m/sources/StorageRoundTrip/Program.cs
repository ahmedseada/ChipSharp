using System;
using System.Diagnostics;
using ChipSharp.Hardware;

Span<byte> bytes = stackalloc byte[32];
Span<byte> back = stackalloc byte[32];
var size = Storage.Size;
var erase = Storage.EraseSize;
var write = Storage.WriteSize;
var unit = erase < 64 ? 64 : erase;
var passed = 0;
if (size >= unit && size % erase == 0 && write <= erase && erase % write == 0)
{
    passed++;
}

var last = size - unit;
passed += Storage.Erase(last, unit) ? 1 : 0;
Storage.Read(last, back);
passed += Program.All(back, 0xFF) ? 1 : 0;
for (var i = 0; i < bytes.Length; i++)
{
    bytes[i] = (byte)(i * 7 + 1);
}

passed += Storage.Write(last, bytes) ? 1 : 0;
passed += Storage.Read(last, back) && Program.Same(back, bytes) ? 1 : 0;
passed += Storage.Write(last, bytes) == (erase == 1) ? 1 : 0;
passed += Storage.Erase(last, unit) ? 1 : 0;
Storage.Read(last, back);
passed += Program.All(back, 0xFF) ? 1 : 0;
Console.WriteLine($"storage {passed} of 8");

partial class Program
{
    internal const int Output = 29, Second = 30, Pass = 31, Fail = 21, Input = 28;
    internal const int AdcPin = 0;
    internal const int PwmPin = 8;
    internal const int UartTx = 9, UartRx = 10;
    internal const int Sda = 23, Scl = 22;
    internal const int Sck = 5, Mosi = 7, Miso = 6;

    internal static bool All(Span<byte> bytes, byte value)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] != value)
            {
                return false;
            }
        }

        return true;
    }

    internal static bool Same(Span<byte> a, Span<byte> b)
    {
        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }

        return true;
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