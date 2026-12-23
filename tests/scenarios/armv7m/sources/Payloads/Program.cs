using System;
using System.Runtime.InteropServices;
using ChipSharp.Hardware;

struct Reading
{
    public ushort Id;
    public short Temperature;
    public uint Time;
}

static class Program
{
    static volatile short Seed = -5;

    static int Sum(ReadOnlySpan<byte> s) { int t = 0; foreach (var b in s) t += b; return t; }

    static void Main()
    {
        var reading = new Reading { Id = 1, Temperature = Seed, Time = 1000 };
        Span<byte> bytes = MemoryMarshal.AsBytes(new Span<Reading>(ref reading));
        Console.WriteLine(bytes.Length);
        Console.WriteLine(Sum(bytes));
        ReadOnlySpan<byte> view = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref reading, 1));
        Console.WriteLine(view[2]);
        Bytes16 packet = default;
        packet[0] = 7;
        MemoryMarshal.Write(packet[1..], in reading);
        Console.WriteLine(Sum(packet));
        var back = MemoryMarshal.Read<Reading>(packet[1..]);
        Console.WriteLine(back.Temperature);
        Span<byte> header = [2, (byte)Seed, 3];
        Console.WriteLine(Sum(header));
    }
}