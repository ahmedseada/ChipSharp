// copies that must be snapshots: SIZE bytes, each part alone (PART) or all (PART 0)
using System.Runtime.CompilerServices; using System.Runtime.InteropServices;
Big a = default, b = default; Set(ref a, 3); Set(ref b, 5);
#if P1 || ALL
{ var c = a; a[1] = 77; a[N.Size - 1] = 78; Console.WriteLine(Sum(ref c)); a = c; Console.WriteLine(Sum(ref a)); var t = a; a = b; b = t; Console.WriteLine(Sum(ref a)); Console.WriteLine(Sum(ref b)); a = a; (a, b) = (b, a); Console.WriteLine(Sum(ref a) ^ Sum(ref b) * 3); }
#endif
#if P2 || ALL
{ Console.WriteLine(Two(a, Bump(ref a, 9))); Console.WriteLine(Sum(ref a)); Console.WriteLine(Alias(a, ref a)); Console.WriteLine(Sum(ref a)); Console.WriteLine(Both(a, a, ref a)); }
#endif
#if P3 || ALL
{ a = Next(a); Console.WriteLine(Sum(ref a)); a = NextRef(ref a); Console.WriteLine(Sum(ref a)); b = NextRef(ref a); Console.WriteLine(Sum(ref b)); a = Next(Next(b)); Console.WriteLine(Sum(ref a)); a = Pick(1, a, b); Console.WriteLine(Sum(ref a)); }
#endif
#if P4 || ALL
{ Copy(ref a, ref a); Console.WriteLine(Sum(ref a)); Copy(ref a, ref b); Console.WriteLine(Sum(ref a)); Exchange(ref a, ref b); Console.WriteLine(Sum(ref a) - Sum(ref b)); b[2] = 1; Exchange(ref b, ref b); Console.WriteLine(Sum(ref b)); }
#endif
#if P5 || ALL
{ Span<byte> m = stackalloc byte[N.Size + 24]; Pattern(m); Overlap(m, 0, 7); Console.WriteLine(Hash(m)); Pattern(m); Overlap(m, 9, 0); Console.WriteLine(Hash(m)); Pattern(m); Overlap(m, 1, 2); Console.WriteLine(Hash(m)); Pattern(m); Overlap(m, 16, 0); Console.WriteLine(Hash(m)); Pattern(m); Overlap(m, 0, 8); Console.WriteLine(Hash(m)); }
#endif
#if P6 || ALL
{ Three t = default; Set(ref t.A, 7); Set(ref t.B, 9); t.K = 5; t.C = t.A; t.A = t.B; t.B = t.C; Console.WriteLine(Sum(ref t.A) + Sum(ref t.B) * 3 + t.K); }
#endif
#if P7 || ALL
{ Kept.S = a; Kept.S[3] = 9; a = Kept.S; Kept.S = b; Console.WriteLine(Sum(ref a)); Console.WriteLine(Static(Kept.S)); Console.WriteLine(Sum(ref Kept.S)); var flash = MemoryMarshal.Read<Big>(Kept.Table); Console.WriteLine(Sum(ref flash)); Console.WriteLine(Whole(MemoryMarshal.Read<Big>(Kept.Table), 3)); }
#endif
#if P8 || ALL
{ var s = 0; for (var i = 0; i < 4; i++) { var o = a; a[i] += 40; if ((i & 1) == 0) b = o; else o = b; s = s * 7 + Sum(ref o) + Whole(o, i); a = Next(o); } Console.WriteLine(s); Console.WriteLine(Whole(i4() > 3 ? a : b, 1)); Console.WriteLine(Whole(default, 6)); Big z = Zero(2); Console.WriteLine(Sum(ref z)); }
#endif
#if TRY
{ Console.WriteLine(Try(a, 0)); Console.WriteLine(Try(a, 1)); Console.WriteLine(Sum(ref a)); Func<Big, int, int> f = Whole; Console.WriteLine(f(a, 4)); f = (x, k) => { x[0] = 1; return Sum(ref x) + k; }; Console.WriteLine(f(a, 4)); Func<int, Big> g = Zero; var q = g(5); Console.WriteLine(Sum(ref q)); IBig v = a[0] == 3 ? new Up() : new Down(); var w = v.Turn(a); Console.WriteLine(Sum(ref w)); v = a[0] == 3 ? new Down() : new Up(); w = v.Turn(w); Console.WriteLine(Sum(ref w)); Base d = a[1] > 0 ? new Child() : new Base(); w = d.Get(w, 3); Console.WriteLine(Sum(ref w)); var held = new Held { X = w }; w[4] = 200; Console.WriteLine(Sum(ref held.X)); held.X = Next(held.X); w = held.X; Console.WriteLine(Sum(ref w)); object boxed = w; w[5] = 9; var back = (Big)boxed; Console.WriteLine(Sum(ref back)); var list = new List<Big> { a, b, w }; list[1] = list[2]; var got = list[1]; Console.WriteLine(Sum(ref got)); var arr = new Big[] { a, b, w }; arr[0] = arr[2]; arr[2][7] = 1; arr[1] = arr[0]; Console.WriteLine(Sum(ref arr[1]) + Sum(ref arr[2])); }
#endif
static int i4() => Kept.Table.Length > 4 ? 4 : 2;
static void Set(ref Big r, int k) { for (var i = 0; i < N.Size; i++) r[i] = (byte)(i * k + 3); }
static int Sum(ref Big x) { var s = 0; for (var i = 0; i < N.Size; i++) s = s * 3 + x[i]; return s; }
static int Bump(ref Big x, int k) { for (var i = 0; i < N.Size; i += 2) x[i] += (byte)k; return x[2]; }
static int Two(Big x, int k) => Sum(ref x) + k;
static int Alias(Big x, ref Big y) { y[0] = 100; y[N.Size - 1] = 101; x[1] = 102; return Sum(ref x) - Sum(ref y); }
static int Both(Big x, Big y, ref Big z) { x[0] = 1; z[1] = 2; return Sum(ref x) + Sum(ref y) * 5 + Sum(ref z) * 7; }
static Big Next(Big x) { for (var i = 1; i < N.Size; i++) x[i] = (byte)(x[i] + x[i - 1]); return x; }
static Big NextRef(ref Big x) { Big r = default; for (var i = 0; i < N.Size; i++) { r[i] = x[N.Size - 1 - i]; x[i] ^= 0x21; } return r; }
static Big Pick(int k, Big x, Big y) => k == 0 ? x : y;
static void Copy(ref Big to, ref Big from) => to = from;
static void Exchange(ref Big x, ref Big y) { var t = x; x = y; y = t; }
static int Static(Big x) { Kept.S[0] = 250; return Sum(ref x); }
static int Whole(Big x, int k) => Sum(ref x) * 2 + k;
static Big Zero(int k) { if (k > 3) return default; Big r = default; r[k] = 5; return r; }
static void Pattern(Span<byte> m) { for (var i = 0; i < m.Length; i++) m[i] = (byte)(i * 11 + 1); }
static int Hash(ReadOnlySpan<byte> m) { var s = 0; foreach (var x in m) s = s * 3 + x; return s; }
static void Overlap(Span<byte> m, int to, int from) => MemoryMarshal.Write(m[to..], MemoryMarshal.Read<Big>(m[from..]));
#if TRY
static int Try(Big x, int k) { Big y = x; try { x[1] = 7; y = x; y[2] = 8; if (k == 1) throw new InvalidOperationException(); x = Next(y); } catch (InvalidOperationException) { return Sum(ref y) + 1; } return Sum(ref x) + Sum(ref y); }
interface IBig { Big Turn(Big x); } class Up : IBig { public Big Turn(Big x) { x[0]++; return x; } } class Down : IBig { public Big Turn(Big x) { x[3]--; return x; } }
class Base { public virtual Big Get(Big x, int k) => x; } class Child : Base { public override Big Get(Big x, int k) { x[k] = (byte)k; return x; } }
class Held { public Big X; }
#endif
static class Kept { public static Big S; public static ReadOnlySpan<byte> Table => [TABLE]; }
static class N { public const int Size = SIZE; }
struct Three { public Big A; public byte K; public Big B, C; }
[InlineArray(SIZE)] struct Big { byte e; }
