using System.Runtime.CompilerServices;
for (var i = 0; i < 300; i++) P.Keep[i] = (byte)(i ^ 90);
Big b = default; for (var i = 0; i < 700; i++) b[i] = (byte)(i * 7);
Console.WriteLine(P.Bad());
Console.WriteLine(P.Hash(b, 3)); Console.WriteLine(P.Bad());
Console.WriteLine(P.Turn(b, 5)[9]); Console.WriteLine(P.Bad());
static class P { public static Buf Keep;
public static int Bad() { var n = 0; for (var i = 0; i < 300; i++) if (Keep[i] != (byte)(i ^ 90)) n++; return n; }
[MethodImpl(MethodImplOptions.NoInlining)] public static int Hash(Big x, int k) { var s = k; for (var i = 0; i < 700; i++) { s = s * 31 + x[i]; x[i] = 0; } return s; }
[MethodImpl(MethodImplOptions.NoInlining)] public static Big Turn(Big x, int k) { for (var i = 0; i < 700; i++) x[i] ^= (byte)(k * i); return x; } }
[InlineArray(300)] struct Buf { byte e; } [InlineArray(700)] struct Big { byte e; }
