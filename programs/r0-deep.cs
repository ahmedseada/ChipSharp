// the coordinator's: a recursion that passes a small struct on, with products by 3 and 40
using System.Runtime.CompilerServices;
Big s = default; for (var i = 0; i < SIZE; i++) s[i] = (byte)(i * 3 + 3);
Console.WriteLine(P.Deep(3, s));
static class P {
[MethodImpl(MethodImplOptions.NoInlining)] public static int Sum(ref Big p) { var h = 0; for (var i = 0; i < SIZE; i++) h = h * 3 + p[i]; return h; }
[MethodImpl(MethodImplOptions.NoInlining)] public static int Deep(int n, Big x) { x[n] = (byte)(n * 40); return n == 0 ? Sum(ref x) : Deep(n - 1, x) + x[n] * 3 + Sum(ref x); } }
[InlineArray(SIZE)] struct Big { byte e; }
