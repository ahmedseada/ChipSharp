using System.Runtime.CompilerServices;
ChipSharp.Hardware.Timing.DelayMilliseconds(400); var b = Make(7, 11, 13, 17); Console.WriteLine(Sum(b)); Console.WriteLine(Sum(Change(b, 5)));
static Big Make(int k, int m, int n, int o) { Big r = default; for (var i = 0; i < 96; i++) r[i] = (byte)(i * k + (i ^ m) - n * (i & 3) + (i % 7) * o + (r[(i * 5) & 63] ^ k)); return r; }
static Big Change(Big x, int k) { for (var i = 0; i < 96; i += k) x[i] ^= 0x55; return x; }
static int Sum(Big x) { var s = 0; for (var i = 0; i < 96; i++) s = s * 3 + x[i]; return s; }
[InlineArray(96)] struct Big { byte e; }
