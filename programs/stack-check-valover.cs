// a function that takes and returns a struct of BIG bytes, on a stack too small for it: it checks in its own frame
using System.Runtime.CompilerServices;
Console.WriteLine("start"); for (var i = 0; i < Kept.Canary.Length; i++) Kept.Canary[i] = 0xA5; Console.WriteLine(Kept.Whole());
Kept.Two = Make(7, 11, 13, 17); Console.WriteLine(Kept.Two[3]); Console.WriteLine("end");
static Big Make(int k, int m, int n, int o) { Big r = default; for (var i = 0; i < BIG; i++) r[i] = (byte)(i * k + (i ^ m) - n * (i & 3) + (i % 7) * o + r[(i * 5) & 63]); return r; }
static class Kept { public static readonly byte[] Canary = new byte[KEEP]; public static Big Two; public static int Whole() { var n = 0; foreach (var b in Canary) if (b == 0xA5) n++; return n; } }
[InlineArray(BIG)] struct Big { byte e; }
