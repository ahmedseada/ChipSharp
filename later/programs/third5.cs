// the third bytes of some sums of an int and an unsigned short, kept in a table
using System;
class Program
{
    static volatile int total = 100_000;
    static volatile ushort more = 60_000;
    static readonly byte[] high = new byte[4];
    static void Main()
    {
        for (int k = 0; k < high.Length; k++)
        {
            high[k] = (byte)((total + more) >> 16);
            total += 70_000;
        }

        foreach (byte b in high) Console.WriteLine(b);
    }
}
