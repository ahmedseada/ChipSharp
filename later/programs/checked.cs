// a long that is added to with overflow checked, and one compared with a number near its largest
using System;
class Program
{
    static volatile int step = 1;
    static readonly long[] numbers = { 5, long.MaxValue - 2, -7, long.MaxValue - 9, 0, long.MinValue, 1L << 33, 4294967295 };
    static readonly byte[] kinds = new byte[8], signs = new byte[8];
    static void Main()
    {
        for (int k = 0; k < kinds.Length; k++)
        {
            long v = numbers[(k * step) & 7];
            kinds[k] = v > long.MaxValue - 5 ? (byte)1 : (byte)(v >> 48);
            signs[k] = (ulong)v >= 0xFFFF_FFFF_0000_0005 ? (byte)3 : v < 4294967296 ? (byte)4 : (byte)5;
        }

        for (int k = 0; k < kinds.Length; k++) Console.WriteLine(kinds[k] * 10 + signs[k]);
    }
}
