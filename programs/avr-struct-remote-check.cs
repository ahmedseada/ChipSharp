using System.Runtime.CompilerServices;
var a = new Rec { Id = 7, Total = 123456789012L };
for (var i = 0; i < 70; i++) a.Data[i] = (byte)(i * 37 + 5);
var before = Hash(a, 1);
var c = Bump(a, 3, 1000000007L, 9);
Console.WriteLine(before); Console.WriteLine(Hash(a, 1) == before ? "kept" : "CHANGED");
Console.WriteLine(Hash(c, 2)); Console.WriteLine(c.Total); Console.WriteLine(c.Id);
Console.WriteLine(Deep(c, 4));
Console.WriteLine(Many(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12));
[MethodImpl(MethodImplOptions.NoInlining)] static int Hash(Rec r, int k) { var h = r.Id + k; for (var i = 0; i < 70; i++) h = h * 31 + r.Data[i]; return h ^ (int)r.Total; }
[MethodImpl(MethodImplOptions.NoInlining)] static Rec Bump(Rec r, int step, long add, byte v) { for (var i = 0; i < 70; i += step) r.Data[i] += v; r.Total += add; r.Id = (short)-r.Id; return r; }
[MethodImpl(MethodImplOptions.NoInlining)] static int Deep(Rec r, int n) { if (n == 0) return Hash(r, 0); r.Data[n] ^= 0xFF; return Deep(r, n - 1) + r.Data[n + 1]; }
[MethodImpl(MethodImplOptions.NoInlining)] static long Many(long a, long b, long c, long d, long e, long f, long g, long h, long i, long j, long k, long l) => a + 2 * b + 3 * c + 5 * d + 7 * e + 11 * f + 13 * g + 17 * h + 19 * i + 23 * j + 29 * k + 31 * l;
struct Rec { public short Id; public Buf Data; public long Total; }
[InlineArray(70)] struct Buf { byte e; }
