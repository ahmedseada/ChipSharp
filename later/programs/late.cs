// a three-way comparison whose constant LLVM knows only after it has unrolled the loop
using System;
class Program
{
    static volatile int a = 5, b = 9;
    static volatile uint c = 5, d = 9;
    static readonly sbyte[] kinds = new sbyte[8];
    static sbyte Order(int x, int y) => (sbyte)(x < y ? -1 : x > y ? 1 : 0);
    static sbyte Order(uint x, uint y) => (sbyte)(x < y ? -1 : x > y ? 1 : 0);
    static void Main()
    {
        int x = a, y = int.MaxValue;
        for (int k = 0; k < 2; k++) { kinds[k] = Order(x, y); y = b; }
        uint u = c, w = uint.MaxValue;
        for (int k = 2; k < 4; k++) { kinds[k] = Order(u, w); w = d; }
        foreach (sbyte s in kinds) Console.WriteLine((int)s);
    }
}
