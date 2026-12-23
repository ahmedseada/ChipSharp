using System;
using System.Runtime.CompilerServices;
using ChipSharp.Hardware;

[InlineArray(5)]
struct Flags { private bool _e0; }

struct Pair { public byte A; public ushort B; }

[InlineArray(3)]
struct Pairs { private Pair _e0; }

static class Program
{
    static volatile byte Seed = 77;
    static Bytes8 Kept;

    static int Sum(ReadOnlySpan<byte> s) { int t = 0; foreach (var b in s) t += b; return t; }
    static int Total(params ReadOnlySpan<byte> s) => Sum(s);
    static int Words(params ReadOnlySpan<ushort> s) { int t = 0; foreach (var w in s) t += w; return t; }
    static void Fill(ref Bytes8 b, byte v) { for (int i = 0; i < Bytes8.Length; i++) b[i] = (byte)(v + i); }

    static void Main()
    {
        byte count = Seed;
        Span<byte> a = [1, 2, count];
        Console.WriteLine(Sum(a));
        ReadOnlySpan<byte> table = [10, 20, 30, 40];
        Console.WriteLine(Sum(table));
        Span<ushort> w = [1000, count, 3];
        Console.WriteLine(w[0] + w[1] + w[2]);
        ReadOnlySpan<int> ints = [100000, 200000, 300000];
        Console.WriteLine(ints[2]);
        Console.WriteLine(Total(1, 2, count));
        Console.WriteLine(Total(count));
        Console.WriteLine(Total());
        Console.WriteLine(Words(500, count));
        Flags f = default;
        f[1] = true;
        f[4] = count > 3;
        int on = 0;
        foreach (var x in f) if (x) on++;
        Console.WriteLine(on);
        Pairs p = default;
        p[0].A = 1;
        p[2].B = count;
        Console.WriteLine(p[0].A + p[2].B);
        Bytes8 b = default;
        Fill(ref b, count);
        Console.WriteLine(Sum(b));
        Console.WriteLine(Sum(b[2..5]));
        Kept[7] = count;
        Console.WriteLine(Sum(Kept));
        int i = count & 7;
        b[i] = 0;
        Console.WriteLine(Sum(b));
        Text16 line = default;
        line[0] = 'o';
        line[1] = 'k';
        ReadOnlySpan<char> t = line[..2];
        Console.WriteLine(t.Length);
        Console.WriteLine(t[1]);
        Console.WriteLine("end");
    }
}