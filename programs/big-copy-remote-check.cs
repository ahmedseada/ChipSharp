using System.Runtime.CompilerServices;
Frame a = default, b = default; a.Fill(3); b.Fill(5);
(a, b) = (b, a); Console.WriteLine($"{P.Hash(a)} {P.Hash(b)}");
a = P.Mix(a, a, 7); Console.WriteLine(P.Hash(a));
var c = a; a.Data[9] = 1; Console.WriteLine($"{P.Hash(c) == P.Hash(a)} {P.Hash(c)}");
a = P.Swap(ref a, a); Console.WriteLine(P.Hash(a));
try { b = P.Throw(b, 0); b = P.Throw(b, 1); } catch (InvalidOperationException) { Console.WriteLine(P.Hash(b)); }
Func<Frame, int> f = x => { x.Data[0]++; return P.Hash(x); }; Console.WriteLine($"{f(c)} {f(c)}");
struct Frame { public int Id; public Buf Data; public long End; public void Fill(int k) { Id = k; End = k * 1000000007L; for (var i = 0; i < 1100; i++) Data[i] = (byte)(i * k + 1); } }
[InlineArray(1100)] struct Buf { byte e; }
static class P {
[MethodImpl(MethodImplOptions.NoInlining)] public static int Hash(Frame x) { var h = x.Id; for (var i = 0; i < 1100; i++) h = h * 31 + x.Data[i]; return h ^ (int)x.End; }
[MethodImpl(MethodImplOptions.NoInlining)] public static Frame Mix(Frame x, in Frame y, int k) { for (var i = 0; i < 1100; i++) x.Data[i] = (byte)(x.Data[i] * k + y.Data[1099 - i]); x.End--; return x; }
[MethodImpl(MethodImplOptions.NoInlining)] public static Frame Swap(ref Frame r, Frame v) { r.Id = 99; r.Data[3] = 0; v.Id += r.Id; return v; }
[MethodImpl(MethodImplOptions.NoInlining)] public static Frame Throw(Frame x, int n) { x.Id += 11; if (n == 1) throw new InvalidOperationException(); return x; } }
