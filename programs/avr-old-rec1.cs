// a tree walk whose helper has a loop and many variables: how deep does it go?
using System;
class Program
{
    static volatile int input = 1;
    static readonly byte[] M = new byte[16];
    static int Mix(int a, int b)
    {
        int v0 = a, v1 = b, v2 = a ^ b, v3 = a + b, v4 = a - b, v5 = a * 3, v6 = b * 5, v7 = a & b, v8 = a | b, v9 = ~a;
        for (int i = 0; i < 4; i++)
        {
            v0 += v1 * M[(v2 + i) & 15]; v1 ^= v3 + i; v2 += v4 * 7; v3 -= v5 ^ M[v6 & 15]; v4 += v6 >> 2; v5 ^= v7 + v0;
            v6 += v8 * M[v9 & 15]; v7 -= v9 ^ v1; v8 += v0 & v2; v9 ^= v3 * (byte)v4; M[i & 15] = (byte)(v0 * v9);
            if ((v0 & 3) == 1) { v2 ^= v9; v5 += v8; } else { v7 += v1; v4 ^= v6; }
        }
        return v0 ^ v1 ^ v2 ^ v3 ^ v4 ^ v5 ^ v6 ^ v7 ^ v8 ^ v9;
    }
    static int Walk(int depth, int seed)
    {
        if (depth == 0) return seed;
        int left = Walk(depth - 1, seed * 3 + 1);
        return left + Mix(seed, depth);
    }
    static void Main()
    {
        for (int d = input; d < 60; d++) Console.WriteLine(d + " " + Walk(d, d * 77 + input));
    }
}
