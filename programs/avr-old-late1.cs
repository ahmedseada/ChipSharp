// a method that copies a struct of 40 bytes (so it checks the stack in its frame) and calls one that takes arguments on the stack
using System;
struct Reading { public long A, B, C, D; public int E, F; }
class Program
{
    static volatile int input = 3;
    static Reading Make(int k)
    {
        Reading r = default;
        r.A = k * 1111L; r.B = k * 2222L; r.C = k * 3333L; r.D = k * 4444L; r.E = k * 5; r.F = k * 6;
        return r;
    }
    static Reading Turn(Reading r, int k)
    {
        for (int i = 0; i < k; i++) { long t = r.A; r.A = r.B + i; r.B = r.C; r.C = r.D; r.D = t; r.E += r.F; }
        return r;
    }
    static long Sum(long a, long b, long c, long d, int n) => n == 0 ? a ^ b * 3 ^ c * 5 ^ d * 7 : Sum(b, c, d, a + n, n - 1);
    static void Main()
    {
        for (int k = input; k < 7; k++)
        {
            Reading r = Turn(Make(k), k);
            Reading s = r;
            Console.WriteLine(Sum(r.A, r.B, r.C, r.D, k));
            s.E++;
            Console.WriteLine(Sum(s.D, s.E, s.F, s.A, 2) + r.E);
        }
    }
}
