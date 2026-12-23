// does a long fit in 32 bits?
using System;
class Program
{
    static volatile int step = 1;
    static readonly long[] numbers = { 5, 4294967295, 4294967296, -1, 9223372036854775807, 70000, 3, 1L << 40 };
    static readonly byte[] kinds = new byte[8];
    static void Main()
    {
        for (int k = 0; k < kinds.Length; k++)
        {
            long v = numbers[(k * step) & 7];
            kinds[k] = (byte)(v > uint.MaxValue ? 1 : 2);
        }

        foreach (byte b in kinds) Console.WriteLine(b);
    }
}
