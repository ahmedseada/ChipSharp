// calls with more than 63 bytes of arguments: numbers alone, small structs and spans, a delegate, an interface, a virtual method, a function pointer, structs, and what must stay a copy
using System.Runtime.CompilerServices;
var u = new Unit { K = 3 };
Console.WriteLine(Longs(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, true, 250));
Console.WriteLine(Doubles(1.5, 2.25, 3.125, 4.5, 5.5, 6.75, 7.5, 8.25, 9.5, 10.5, (byte)200, 7.25f) == 1.5 * 1 + 2.25 * 2 + 3.125 * 3 + 4.5 * 4 + 5.5 * 5 + 6.75 * 6 + 7.5 * 7 + 8.25 * 8 + 9.5 * 9 + 10.5 * 10 + 200 + 7.25f);
Console.WriteLine(Bytes(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45));
Span<byte> s1 = stackalloc byte[4] { 1, 2, 3, 4 }, s2 = stackalloc byte[4] { 5, 6, 7, 8 };
var p = new P3 { A = 9, B = 300, C = 7 };
Console.WriteLine(Spans(s1, s2, s1, s2, p, p, s2, s1, s2, s1, s2, p, (byte)99));
Big a = default, b = default; Set(ref a, 3); Set(ref b, 5); Console.WriteLine(TwoBig(a, b, 77)); Console.WriteLine(TwoBig2(a, b, 78)); Console.WriteLine(TwoBig(b, a, 79));
  Console.WriteLine(Changes(a, 9)); Console.WriteLine(Sum(ref a)); a = Same(a, b, 1); Console.WriteLine(Sum(ref a)); a = Same(b, a, 0); Console.WriteLine(Sum(ref a)); Console.WriteLine(Deep(a, 3)); Console.WriteLine(Sum(ref a)); Console.WriteLine(Zeros(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, false, 0)); Console.WriteLine(Gen(a, (byte)4, 1) + Gen(b, (byte)200, 2));
Console.WriteLine(CallI(ref u));
static int CallI<T>(ref T x) where T : struct, IUnit { Big a = default; Set(ref a, 11); return x.Take(1, a, 2, 200) + x.Take(5, a, 6, 100); }
[MethodImpl(MethodImplOptions.NoInlining)] static long Longs(long a, long b, long c, long d, long e, long f, long g, long h, long i, long j, long k, bool l, byte m) => a + b * 2 + c * 3 + d * 5 + e * 7 + f * 11 + g * 13 + h * 17 + i * 19 + j * 23 + k * 29 + (l ? 1000 : 0) + m * 31;
static double Doubles(double a, double b, double c, double d, double e, double f, double g, double h, double i, double j, byte k, float l) => a + b * 2 + c * 3 + d * 4 + e * 5 + f * 6 + g * 7 + h * 8 + i * 9 + j * 10 + k + l;
static int Bytes(byte a1, byte a2, byte a3, byte a4, byte a5, byte a6, byte a7, byte a8, byte a9, byte b0, byte b1, byte b2, byte b3, byte b4, byte b5, byte b6, byte b7, byte b8, byte b9, byte c0, byte c1, byte c2, byte c3, byte c4, byte c5, byte c6, byte c7, byte c8, byte c9, byte d0, byte d1, byte d2, byte d3, byte d4, byte d5, byte d6, byte d7, byte d8, byte d9, byte e0, byte e1, byte e2, byte e3, byte e4, byte e5) { var s = 0; ReadOnlySpan<byte> all = [a1, a2, a3, a4, a5, a6, a7, a8, a9, b0, b1, b2, b3, b4, b5, b6, b7, b8, b9, c0, c1, c2, c3, c4, c5, c6, c7, c8, c9, d0, d1, d2, d3, d4, d5, d6, d7, d8, d9, e0, e1, e2, e3, e4, e5]; foreach (var x in all) s = s * 3 + x; return s; }
static int Spans(Span<byte> a, Span<byte> b, Span<byte> c, Span<byte> d, P3 p, P3 q, Span<byte> e, Span<byte> f, Span<byte> g, Span<byte> h, Span<byte> i, P3 r, byte z) => a[0] + b[1] * 3 + c[2] * 5 + d[3] * 7 + p.A * 11 + p.B * 13 + p.C * 17 + q.B * 19 + e[0] * 23 + f[1] * 29 + g[2] * 31 + h[3] * 37 + i[0] * 41 + r.C * 43 + r.B * 47 + z * 53 + a.Length + i.Length;
static int TwoBig(Big x, Big y, byte k) { var s = (int)k; for (var i = 0; i < N.Size; i++) s = s * 3 + x[i] - y[i] * 2; return s; }
static int TwoBig2(Big x, Big y, byte k) { var s = (int)k; for (var i = 0; i < N.Size; i++) s = s * 5 + y[i] - x[i] * 2; return s; }
static int Changes(Big x, int k) { for (var i = 0; i < N.Size; i += 3) x[i] ^= (byte)k; return Sum(ref x); }
static Big Same(Big x, Big y, int which) { if (which == 0) { x[1] = 99; return x; } y[2] = 98; return y; }
static int Deep(Big x, int n) { x[n] = (byte)(n * 40); return n == 0 ? Sum(ref x) : Deep(x, n - 1) + x[n] * 3 + Sum(ref x); }
static int Zeros(long a, long b, long c, long d, long e, long f, long g, long h, byte i, byte j, byte k, byte l, bool m, short n) => (int)(a + b + c + d + e + f + g + h) + i + j + k + l + (m ? 5 : 6) + n;
static int Gen<T>(T x, byte k, int j) where T : struct { Pair<T> p = default; p.Second = k; p.First = x; return Read(p, j) + k; }
static int Read<T>(Pair<T> p, int j) where T : struct => p.Second * j;
static void Set(ref Big r, int k) { for (var i = 0; i < N.Size; i++) r[i] = (byte)(i * k + 3); }
static int Sum(ref Big x) { var s = 0; for (var i = 0; i < N.Size; i++) s = s * 3 + x[i]; return s; }
static class N { public const int Size = SIZE; }
interface IUnit { int Take(int a, Big b, int c, byte d); }
struct Unit : IUnit { public int K; public int Take(int a, Big b, int c, byte d) { var s = a + c * 3 + d * 5 + K; for (var i = 0; i < N.Size; i++) { s = s * 3 + b[i]; b[i] = 0; } return s; } }
struct Pair<T> where T : struct { public T First; public byte Second; }
struct P3 { public byte A; public short B; public byte C; }
[InlineArray(SIZE)] struct Big { byte e; }
