// a number plus one whose low 16 bits are a constant and whose high 16 bits are not, used twice
using System;
class Program
{
    static volatile int input = 1;
    static int Mix(int x, byte high)
    {
        int y = (high << 16) | 1488;
        return (x * 31 + y) * 31 ^ y;
    }
    static void Main()
    {
        for (int k = input; k < 5; k++)
        {
            Console.WriteLine(Mix(k * 1000, (byte)k));
            Console.WriteLine(Mix(k * 40000 + 30000, (byte)(k * 7)));
        }
    }
}
