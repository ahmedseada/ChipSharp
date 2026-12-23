using System.Globalization;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The programs that showed the products LLVM 22.1.8 loses in r0 on an AVR (r/avr-r0-product: AvrProducts, 9dd15817,
/// c22bf77b, 3c4f2f1c) and the frame pointer fault of c7734e10 (r/avr-old-workarounds), as their pieces ran them against
/// .NET: written without <c>using System;</c> where they were, so they compile with <see cref="AvrStructPrograms.Usings"/>.
/// </summary>
internal static class AvrProductPrograms
{
    /// <summary><see cref="DeepTemplate"/> with a struct of <paramref name="size"/> bytes.</summary>
    public static string Deep(int size) =>
        DeepTemplate.Replace("SIZE", size.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    /// <summary>
    /// A recursion that passes a struct of SIZE bytes on by value, with products by 3 and 40 (r/avr-r0-product,
    /// the coordinator's): at 24 bytes it printed 1616315698 for .NET's 1616315266 before the repair.
    /// </summary>
    private const string DeepTemplate = """
        // the coordinator's: a recursion that passes a small struct on, with products by 3 and 40
        using System.Runtime.CompilerServices;
        Big s = default; for (var i = 0; i < SIZE; i++) s[i] = (byte)(i * 3 + 3);
        Console.WriteLine(P.Deep(3, s));
        static class P {
        [MethodImpl(MethodImplOptions.NoInlining)] public static int Sum(ref Big p) { var h = 0; for (var i = 0; i < SIZE; i++) h = h * 3 + p[i]; return h; }
        [MethodImpl(MethodImplOptions.NoInlining)] public static int Deep(int n, Big x) { x[n] = (byte)(n * 40); return n == 0 ? Sum(ref x) : Deep(n - 1, x) + x[n] * 3 + Sum(ref x); } }
        [InlineArray(SIZE)] struct Big { byte e; }
        """;

    /// <summary>A struct of 80 bytes on the stack whose far fields get products: the store itself reads r0 (<c>std Y+62, r0</c>).</summary>
    public const string Far = """
        // a struct on the stack whose far fields get products: the store itself reads r0
        using System.Runtime.CompilerServices;
        Console.WriteLine(P.A(3, 41)); Console.WriteLine(P.A(7, 201)); Console.WriteLine(P.B(250, 9, 3)); Console.WriteLine(P.C(77, 5, 9));
        static class P {
        [MethodImpl(MethodImplOptions.NoInlining)] public static int A(byte x, byte y) { S s = default; s.F1 = x; s.F70 = (byte)(x * y); s.F75 = (byte)(y * 3); return Sum(ref s); }
        [MethodImpl(MethodImplOptions.NoInlining)] public static int B(byte x, byte y, byte z) { S s = default; var p = (byte)(x * y); s.F66 = p; s.F2 = z; s.F71 = p; s.F72 = (byte)(p * z); return Sum(ref s) + p; }
        [MethodImpl(MethodImplOptions.NoInlining)] public static int C(byte x, byte y, byte z) { S s = default; for (byte k = 0; k < 3; k++) { s.F68 = (byte)(x * y + k); s.F69 = (byte)(s.F68 * z); s.F70 += (byte)(s.F69 * s.F68); } return Sum(ref s); }
        static int Sum(ref S s) { var h = 0; h = h * 3 + s.F0; h = h * 3 + s.F1; h = h * 3 + s.F2; h = h * 3 + s.F3; h = h * 3 + s.F4; h = h * 3 + s.F5; h = h * 3 + s.F6; h = h * 3 + s.F7; h = h * 3 + s.F8; h = h * 3 + s.F9; h = h * 3 + s.F10; h = h * 3 + s.F11; h = h * 3 + s.F12; h = h * 3 + s.F13; h = h * 3 + s.F14; h = h * 3 + s.F15; h = h * 3 + s.F16; h = h * 3 + s.F17; h = h * 3 + s.F18; h = h * 3 + s.F19; h = h * 3 + s.F20; h = h * 3 + s.F21; h = h * 3 + s.F22; h = h * 3 + s.F23; h = h * 3 + s.F24; h = h * 3 + s.F25; h = h * 3 + s.F26; h = h * 3 + s.F27; h = h * 3 + s.F28; h = h * 3 + s.F29; h = h * 3 + s.F30; h = h * 3 + s.F31; h = h * 3 + s.F32; h = h * 3 + s.F33; h = h * 3 + s.F34; h = h * 3 + s.F35; h = h * 3 + s.F36; h = h * 3 + s.F37; h = h * 3 + s.F38; h = h * 3 + s.F39; h = h * 3 + s.F40; h = h * 3 + s.F41; h = h * 3 + s.F42; h = h * 3 + s.F43; h = h * 3 + s.F44; h = h * 3 + s.F45; h = h * 3 + s.F46; h = h * 3 + s.F47; h = h * 3 + s.F48; h = h * 3 + s.F49; h = h * 3 + s.F50; h = h * 3 + s.F51; h = h * 3 + s.F52; h = h * 3 + s.F53; h = h * 3 + s.F54; h = h * 3 + s.F55; h = h * 3 + s.F56; h = h * 3 + s.F57; h = h * 3 + s.F58; h = h * 3 + s.F59; h = h * 3 + s.F60; h = h * 3 + s.F61; h = h * 3 + s.F62; h = h * 3 + s.F63; h = h * 3 + s.F64; h = h * 3 + s.F65; h = h * 3 + s.F66; h = h * 3 + s.F67; h = h * 3 + s.F68; h = h * 3 + s.F69; h = h * 3 + s.F70; h = h * 3 + s.F71; h = h * 3 + s.F72; h = h * 3 + s.F73; h = h * 3 + s.F74; h = h * 3 + s.F75; h = h * 3 + s.F76; h = h * 3 + s.F77; h = h * 3 + s.F78; h = h * 3 + s.F79; return h; }
        }
        struct S { public byte F0, F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12, F13, F14, F15, F16, F17, F18, F19, F20, F21, F22, F23, F24, F25, F26, F27, F28, F29, F30, F31, F32, F33, F34, F35, F36, F37, F38, F39, F40, F41, F42, F43, F44, F45, F46, F47, F48, F49, F50, F51, F52, F53, F54, F55, F56, F57, F58, F59, F60, F61, F62, F63, F64, F65, F66, F67, F68, F69, F70, F71, F72, F73, F74, F75, F76, F77, F78, F79; }
        """;

    /// <summary>A generated method of 30 ints and products, with calls between (r/avr-r0-product's k21).</summary>
    public const string K21 = """
        Console.WriteLine(P.Run(3, 40)); Console.WriteLine(P.Run(7, 200)); Console.WriteLine(P.Run(250, 9));
        static class P { static readonly byte[] M = new byte[32]; static readonly int[] W = new int[8];
         public static int Run(int x, int y) { for (var i = 0; i < 32; i++) M[i] = (byte)(i * x + y); for (var i = 0; i < 8; i++) W[i] = i * y - x; var a = Work((byte)x, (byte)y, x & 15); foreach (var m in M) a = a * 3 + m; foreach (var w in W) a = a * 5 + w; return a; }
         static int Work(byte x, byte y, int z) {
          var v0 = M[(z + 0) & 31] * 2 + 0 * z;
          var v1 = M[(z + 1) & 31] * 4 + 1 * z;
          var v2 = M[(z + 2) & 31] * 2 + 2 * z;
          var v3 = M[(z + 3) & 31] * 5 + 3 * z;
          var v4 = M[(z + 4) & 31] * 4 + 4 * z;
          var v5 = M[(z + 5) & 31] * 1 + 5 * z;
          var v6 = M[(z + 6) & 31] * 1 + 6 * z;
          var v7 = M[(z + 7) & 31] * 5 + 7 * z;
          var v8 = M[(z + 8) & 31] * 1 + 8 * z;
          var v9 = M[(z + 9) & 31] * 3 + 9 * z;
          var v10 = M[(z + 10) & 31] * 1 + 10 * z;
          var v11 = M[(z + 11) & 31] * 4 + 11 * z;
          var v12 = M[(z + 12) & 31] * 1 + 12 * z;
          var v13 = M[(z + 13) & 31] * 1 + 13 * z;
          var v14 = M[(z + 14) & 31] * 4 + 14 * z;
          var v15 = M[(z + 15) & 31] * 2 + 15 * z;
          var v16 = M[(z + 16) & 31] * 1 + 16 * z;
          var v17 = M[(z + 17) & 31] * 1 + 17 * z;
          var v18 = M[(z + 18) & 31] * 2 + 18 * z;
          var v19 = M[(z + 19) & 31] * 5 + 19 * z;
          var v20 = M[(z + 20) & 31] * 4 + 20 * z;
          var v21 = M[(z + 21) & 31] * 5 + 21 * z;
          var v22 = M[(z + 22) & 31] * 1 + 22 * z;
          var v23 = M[(z + 23) & 31] * 2 + 23 * z;
          var v24 = M[(z + 24) & 31] * 2 + 24 * z;
          var v25 = M[(z + 25) & 31] * 3 + 25 * z;
          var v26 = M[(z + 26) & 31] * 4 + 26 * z;
          var v27 = M[(z + 27) & 31] * 4 + 27 * z;
          var v28 = M[(z + 28) & 31] * 4 + 28 * z;
          var v29 = M[(z + 29) & 31] * 5 + 29 * z;
          var h = Down(x, z & 3);
          { var p = (byte)((byte)v12 * 34); M[(z + 0) & 31] = p; W[4] = v28 + v24; W[7] = v16 + v14 ^ v4; M[(z + 11) & 31] = (byte)(p * 7); }
          h += Down((byte)v12, 2); v15 += h;
          { var p = (byte)((byte)v16 * 32); M[(z + 3) & 31] = p; W[2] = v27 ^ v2; W[6] = v14 + v18 - v13; M[(z + 4) & 31] = (byte)(p * 8); }
          { var p = (byte)(x * y); M[(z + 2) & 31] = p; W[4] = v5 + v27; W[4] = v13 - v29 - v15; M[(z + 6) & 31] = (byte)(p * 7); }
          h += Down((byte)v23, 2); v4 += h;
          { var p = (byte)((byte)v2 * y); M[(z + 4) & 31] = p; W[5] = v21 ^ v1; W[0] = v29 + v16 - v4; M[(z + 5) & 31] = (byte)(p * 8); }
          { var p = (byte)((byte)v14 * y); M[(z + 6) & 31] = p; W[5] = v12 ^ v7; W[5] = v9 + v24 + v22; M[(z + 14) & 31] = (byte)(p * 6); }
          h = h * 31 + v0; h = h * 31 + v1; h = h * 31 + v2; h = h * 31 + v3; h = h * 31 + v4; h = h * 31 + v5; h = h * 31 + v6; h = h * 31 + v7; h = h * 31 + v8; h = h * 31 + v9; h = h * 31 + v10; h = h * 31 + v11; h = h * 31 + v12; h = h * 31 + v13; h = h * 31 + v14; h = h * 31 + v15; h = h * 31 + v16; h = h * 31 + v17; h = h * 31 + v18; h = h * 31 + v19; h = h * 31 + v20; h = h * 31 + v21; h = h * 31 + v22; h = h * 31 + v23; h = h * 31 + v24; h = h * 31 + v25; h = h * 31 + v26; h = h * 31 + v27; h = h * 31 + v28; h = h * 31 + v29; return h; }
         static int Down(byte a, int n) => n == 0 ? a : Down((byte)(a + 7), n - 1) * 3 + n;
        }
        """;

    /// <summary>The same with other products and calls (k24).</summary>
    public const string K24 = """
        Console.WriteLine(P.Run(3, 40)); Console.WriteLine(P.Run(7, 200)); Console.WriteLine(P.Run(250, 9));
        static class P { static readonly byte[] M = new byte[32]; static readonly int[] W = new int[8];
         public static int Run(int x, int y) { for (var i = 0; i < 32; i++) M[i] = (byte)(i * x + y); for (var i = 0; i < 8; i++) W[i] = i * y - x; var a = Work((byte)x, (byte)y, x & 15); foreach (var m in M) a = a * 3 + m; foreach (var w in W) a = a * 5 + w; return a; }
         static int Work(byte x, byte y, int z) {
          var v0 = M[(z + 0) & 31] * 1 + 0 * z;
          var v1 = M[(z + 1) & 31] * 4 + 1 * z;
          var v2 = M[(z + 2) & 31] * 3 + 2 * z;
          var v3 = M[(z + 3) & 31] * 2 + 3 * z;
          var v4 = M[(z + 4) & 31] * 2 + 4 * z;
          var v5 = M[(z + 5) & 31] * 3 + 5 * z;
          var v6 = M[(z + 6) & 31] * 1 + 6 * z;
          var v7 = M[(z + 7) & 31] * 4 + 7 * z;
          var v8 = M[(z + 8) & 31] * 2 + 8 * z;
          var v9 = M[(z + 9) & 31] * 3 + 9 * z;
          var v10 = M[(z + 10) & 31] * 5 + 10 * z;
          var v11 = M[(z + 11) & 31] * 1 + 11 * z;
          var v12 = M[(z + 12) & 31] * 4 + 12 * z;
          var v13 = M[(z + 13) & 31] * 2 + 13 * z;
          var v14 = M[(z + 14) & 31] * 4 + 14 * z;
          var v15 = M[(z + 15) & 31] * 3 + 15 * z;
          var v16 = M[(z + 16) & 31] * 4 + 16 * z;
          var v17 = M[(z + 17) & 31] * 2 + 17 * z;
          var v18 = M[(z + 18) & 31] * 1 + 18 * z;
          var v19 = M[(z + 19) & 31] * 4 + 19 * z;
          var v20 = M[(z + 20) & 31] * 1 + 20 * z;
          var v21 = M[(z + 21) & 31] * 4 + 21 * z;
          var v22 = M[(z + 22) & 31] * 1 + 22 * z;
          var v23 = M[(z + 23) & 31] * 2 + 23 * z;
          var v24 = M[(z + 24) & 31] * 4 + 24 * z;
          var v25 = M[(z + 25) & 31] * 1 + 25 * z;
          var v26 = M[(z + 26) & 31] * 2 + 26 * z;
          var v27 = M[(z + 27) & 31] * 4 + 27 * z;
          var v28 = M[(z + 28) & 31] * 5 + 28 * z;
          var v29 = M[(z + 29) & 31] * 4 + 29 * z;
          var v30 = M[(z + 30) & 31] * 4 + 30 * z;
          var h = Down(x, z & 3);
          { var p = (byte)((byte)v28 * y); M[(z + 6) & 31] = p; W[3] = v11 ^ v28; W[1] = v11 + v25 + v13; M[(z + 15) & 31] = (byte)(p * 9); }
          h += Down((byte)v9, 2); v0 += h;
          { var p = (byte)((byte)v15 * 58); M[(z + 15) & 31] = p; W[3] = v25 ^ v16; W[6] = v6 ^ v2 - v3; M[(z + 31) & 31] = (byte)(p * 3); }
          { var p = (byte)((byte)v8 * 41); M[(z + 25) & 31] = p; W[2] = v14 + v25; W[2] = v1 - v4 + v16; M[(z + 31) & 31] = (byte)(p * 4); }
          h += Down((byte)v21, 2); v0 += h;
          { var p = (byte)(x * 41); M[(z + 24) & 31] = p; W[3] = v8 ^ v19; W[2] = v21 - v1 ^ v17; M[(z + 13) & 31] = (byte)(p * 7); }
          h += Down((byte)v26, 2); v4 += h;
          { var p = (byte)((byte)v2 * y); M[(z + 7) & 31] = p; W[1] = v27 - v26; W[6] = v12 - v13 + v8; M[(z + 30) & 31] = (byte)(p * 3); }
          h = h * 31 + v0; h = h * 31 + v1; h = h * 31 + v2; h = h * 31 + v3; h = h * 31 + v4; h = h * 31 + v5; h = h * 31 + v6; h = h * 31 + v7; h = h * 31 + v8; h = h * 31 + v9; h = h * 31 + v10; h = h * 31 + v11; h = h * 31 + v12; h = h * 31 + v13; h = h * 31 + v14; h = h * 31 + v15; h = h * 31 + v16; h = h * 31 + v17; h = h * 31 + v18; h = h * 31 + v19; h = h * 31 + v20; h = h * 31 + v21; h = h * 31 + v22; h = h * 31 + v23; h = h * 31 + v24; h = h * 31 + v25; h = h * 31 + v26; h = h * 31 + v27; h = h * 31 + v28; h = h * 31 + v29; h = h * 31 + v30; return h; }
         static int Down(byte a, int n) => n == 0 ? a : Down((byte)(a + 7), n - 1) * 3 + n;
        }
        """;

    /// <summary>The same (k31).</summary>
    public const string K31 = """
        Console.WriteLine(P.Run(3, 40)); Console.WriteLine(P.Run(7, 200)); Console.WriteLine(P.Run(250, 9));
        static class P { static readonly byte[] M = new byte[32]; static readonly int[] W = new int[8];
         public static int Run(int x, int y) { for (var i = 0; i < 32; i++) M[i] = (byte)(i * x + y); for (var i = 0; i < 8; i++) W[i] = i * y - x; var a = Work((byte)x, (byte)y, x & 15); foreach (var m in M) a = a * 3 + m; foreach (var w in W) a = a * 5 + w; return a; }
         static int Work(byte x, byte y, int z) {
          var v0 = M[(z + 0) & 31] * 2 + 0 * z;
          var v1 = M[(z + 1) & 31] * 2 + 1 * z;
          var v2 = M[(z + 2) & 31] * 3 + 2 * z;
          var v3 = M[(z + 3) & 31] * 1 + 3 * z;
          var v4 = M[(z + 4) & 31] * 3 + 4 * z;
          var v5 = M[(z + 5) & 31] * 5 + 5 * z;
          var v6 = M[(z + 6) & 31] * 1 + 6 * z;
          var v7 = M[(z + 7) & 31] * 5 + 7 * z;
          var v8 = M[(z + 8) & 31] * 1 + 8 * z;
          var v9 = M[(z + 9) & 31] * 5 + 9 * z;
          var v10 = M[(z + 10) & 31] * 4 + 10 * z;
          var v11 = M[(z + 11) & 31] * 4 + 11 * z;
          var v12 = M[(z + 12) & 31] * 1 + 12 * z;
          var v13 = M[(z + 13) & 31] * 5 + 13 * z;
          var v14 = M[(z + 14) & 31] * 4 + 14 * z;
          var v15 = M[(z + 15) & 31] * 4 + 15 * z;
          var v16 = M[(z + 16) & 31] * 4 + 16 * z;
          var v17 = M[(z + 17) & 31] * 5 + 17 * z;
          var v18 = M[(z + 18) & 31] * 1 + 18 * z;
          var v19 = M[(z + 19) & 31] * 3 + 19 * z;
          var v20 = M[(z + 20) & 31] * 3 + 20 * z;
          var v21 = M[(z + 21) & 31] * 1 + 21 * z;
          var v22 = M[(z + 22) & 31] * 5 + 22 * z;
          var v23 = M[(z + 23) & 31] * 2 + 23 * z;
          var v24 = M[(z + 24) & 31] * 3 + 24 * z;
          var v25 = M[(z + 25) & 31] * 3 + 25 * z;
          var v26 = M[(z + 26) & 31] * 2 + 26 * z;
          var v27 = M[(z + 27) & 31] * 1 + 27 * z;
          var v28 = M[(z + 28) & 31] * 1 + 28 * z;
          var v29 = M[(z + 29) & 31] * 1 + 29 * z;
          var v30 = M[(z + 30) & 31] * 4 + 30 * z;
          var v31 = M[(z + 31) & 31] * 2 + 31 * z;
          var v32 = M[(z + 32) & 31] * 3 + 32 * z;
          var h = Down(x, z & 3);
          { var p = (byte)(x * y); M[(z + 27) & 31] = p; W[2] = v20 + v28; W[0] = v27 ^ v18 ^ v26; M[(z + 3) & 31] = (byte)(p * 3); }
          { var p = (byte)((byte)v14 * 14); M[(z + 9) & 31] = p; W[3] = v5 ^ v29; W[7] = v13 ^ v1 - v2; M[(z + 0) & 31] = (byte)(p * 5); }
          h += Down((byte)v21, 2); v6 += h;
          { var p = (byte)(x * 13); M[(z + 27) & 31] = p; W[7] = v4 ^ v32; W[2] = v30 + v10 + v31; M[(z + 22) & 31] = (byte)(p * 3); }
          h += Down((byte)v22, 2); v19 += h;
          { var p = (byte)((byte)v27 * 52); M[(z + 20) & 31] = p; W[3] = v9 + v3; W[2] = v14 - v30 - v5; M[(z + 11) & 31] = (byte)(p * 8); }
          h = h * 31 + v0; h = h * 31 + v1; h = h * 31 + v2; h = h * 31 + v3; h = h * 31 + v4; h = h * 31 + v5; h = h * 31 + v6; h = h * 31 + v7; h = h * 31 + v8; h = h * 31 + v9; h = h * 31 + v10; h = h * 31 + v11; h = h * 31 + v12; h = h * 31 + v13; h = h * 31 + v14; h = h * 31 + v15; h = h * 31 + v16; h = h * 31 + v17; h = h * 31 + v18; h = h * 31 + v19; h = h * 31 + v20; h = h * 31 + v21; h = h * 31 + v22; h = h * 31 + v23; h = h * 31 + v24; h = h * 31 + v25; h = h * 31 + v26; h = h * 31 + v27; h = h * 31 + v28; h = h * 31 + v29; h = h * 31 + v30; h = h * 31 + v31; h = h * 31 + v32; return h; }
         static int Down(byte a, int n) => n == 0 ? a : Down((byte)(a + 7), n - 1) * 3 + n;
        }
        """;

    /// <summary>The same (k34).</summary>
    public const string K34 = """
        Console.WriteLine(P.Run(3, 40)); Console.WriteLine(P.Run(7, 200)); Console.WriteLine(P.Run(250, 9));
        static class P { static readonly byte[] M = new byte[32]; static readonly int[] W = new int[8];
         public static int Run(int x, int y) { for (var i = 0; i < 32; i++) M[i] = (byte)(i * x + y); for (var i = 0; i < 8; i++) W[i] = i * y - x; var a = Work((byte)x, (byte)y, x & 15); foreach (var m in M) a = a * 3 + m; foreach (var w in W) a = a * 5 + w; return a; }
         static int Work(byte x, byte y, int z) {
          var v0 = M[(z + 0) & 31] * 1 + 0 * z;
          var v1 = M[(z + 1) & 31] * 1 + 1 * z;
          var v2 = M[(z + 2) & 31] * 4 + 2 * z;
          var v3 = M[(z + 3) & 31] * 3 + 3 * z;
          var v4 = M[(z + 4) & 31] * 1 + 4 * z;
          var v5 = M[(z + 5) & 31] * 2 + 5 * z;
          var v6 = M[(z + 6) & 31] * 1 + 6 * z;
          var v7 = M[(z + 7) & 31] * 4 + 7 * z;
          var v8 = M[(z + 8) & 31] * 1 + 8 * z;
          var v9 = M[(z + 9) & 31] * 5 + 9 * z;
          var v10 = M[(z + 10) & 31] * 3 + 10 * z;
          var v11 = M[(z + 11) & 31] * 1 + 11 * z;
          var v12 = M[(z + 12) & 31] * 3 + 12 * z;
          var v13 = M[(z + 13) & 31] * 2 + 13 * z;
          var v14 = M[(z + 14) & 31] * 3 + 14 * z;
          var v15 = M[(z + 15) & 31] * 4 + 15 * z;
          var v16 = M[(z + 16) & 31] * 2 + 16 * z;
          var v17 = M[(z + 17) & 31] * 1 + 17 * z;
          var v18 = M[(z + 18) & 31] * 5 + 18 * z;
          var v19 = M[(z + 19) & 31] * 1 + 19 * z;
          var v20 = M[(z + 20) & 31] * 5 + 20 * z;
          var v21 = M[(z + 21) & 31] * 5 + 21 * z;
          var v22 = M[(z + 22) & 31] * 5 + 22 * z;
          var v23 = M[(z + 23) & 31] * 2 + 23 * z;
          var v24 = M[(z + 24) & 31] * 1 + 24 * z;
          var v25 = M[(z + 25) & 31] * 2 + 25 * z;
          var v26 = M[(z + 26) & 31] * 1 + 26 * z;
          var v27 = M[(z + 27) & 31] * 2 + 27 * z;
          var v28 = M[(z + 28) & 31] * 1 + 28 * z;
          var v29 = M[(z + 29) & 31] * 5 + 29 * z;
          var v30 = M[(z + 30) & 31] * 5 + 30 * z;
          var v31 = M[(z + 31) & 31] * 4 + 31 * z;
          var v32 = M[(z + 32) & 31] * 4 + 32 * z;
          var v33 = M[(z + 33) & 31] * 1 + 33 * z;
          var h = Down(x, z & 3);
          { var p = (byte)((byte)v26 * y); M[(z + 8) & 31] = p; W[1] = v4 ^ v24; W[2] = v32 + v31 + v4; M[(z + 9) & 31] = (byte)(p * 8); }
          h += Down((byte)v11, 2); v8 += h;
          { var p = (byte)((byte)v25 * 56); M[(z + 26) & 31] = p; W[3] = v12 - v24; W[0] = v4 ^ v4 - v27; M[(z + 21) & 31] = (byte)(p * 11); }
          { var p = (byte)(x * 12); M[(z + 23) & 31] = p; W[3] = v12 + v0; W[6] = v32 + v0 ^ v13; M[(z + 20) & 31] = (byte)(p * 3); }
          h += Down((byte)v27, 2); v33 += h;
          { var p = (byte)(x * y); M[(z + 13) & 31] = p; W[5] = v2 ^ v6; W[3] = v17 - v15 - v11; M[(z + 5) & 31] = (byte)(p * 4); }
          h += Down((byte)v0, 2); v17 += h;
          { var p = (byte)(x * y); M[(z + 5) & 31] = p; W[6] = v5 - v31; W[4] = v32 - v4 + v20; M[(z + 6) & 31] = (byte)(p * 11); }
          h += Down((byte)v25, 2); v11 += h;
          h = h * 31 + v0; h = h * 31 + v1; h = h * 31 + v2; h = h * 31 + v3; h = h * 31 + v4; h = h * 31 + v5; h = h * 31 + v6; h = h * 31 + v7; h = h * 31 + v8; h = h * 31 + v9; h = h * 31 + v10; h = h * 31 + v11; h = h * 31 + v12; h = h * 31 + v13; h = h * 31 + v14; h = h * 31 + v15; h = h * 31 + v16; h = h * 31 + v17; h = h * 31 + v18; h = h * 31 + v19; h = h * 31 + v20; h = h * 31 + v21; h = h * 31 + v22; h = h * 31 + v23; h = h * 31 + v24; h = h * 31 + v25; h = h * 31 + v26; h = h * 31 + v27; h = h * 31 + v28; h = h * 31 + v29; h = h * 31 + v30; h = h * 31 + v31; h = h * 31 + v32; h = h * 31 + v33; return h; }
         static int Down(byte a, int n) => n == 0 ? a : Down((byte)(a + 7), n - 1) * 3 + n;
        }
        """;

    /// <summary>
    /// A method that copies a struct of 40 bytes, so that it checks the stack in its frame, and calls one that takes
    /// arguments on the stack (r/avr-old-workarounds): 47609712495669 for 19509 before c7734e10.
    /// </summary>
    public const string Late1 = """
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
        """;

    /// <summary>A tree walk whose helper has a loop and many variables, 59 lines of it (r/avr-old-workarounds' rec1).</summary>
    public const string Rec1 = """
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
        """;

    /// <summary>A generated program of structs, loops and products that printed wrong numbers before c7734e10 (shp38).</summary>
    public const string Shp38 = """
        using System;

        struct S0
        {
            public int F0;
            public byte F1;
            public ulong F2;
            public byte F3;
            public sbyte F4;
            public byte F5;
            public byte F6;
            public ushort F7;
            public byte F8;
            public long F9;
        }

        struct S1
        {
            public short F0;
            public int F1;
            public short F2;
            public uint F3;
            public int F4;
            public ushort F5;
            public int F6;
            public sbyte F7;
            public int F8;
            public ushort F9;
            public sbyte F10;
            public sbyte F11;
            public ulong F12;
            public ushort F13;
            public float F14;
        }

        class Program
        {
            static volatile int input = 1;
            static readonly int[] Seeds = { 0, 1, 7, 100, 127, 128, 200, 255, -1, 2147483647, -2147483648, 65535, -32768, 40000, -129, 300 };
            static readonly byte[] M = new byte[32];
            static readonly short[] H = new short[8];
            static readonly int[] W = new int[8];
            static readonly long[] L = new long[4];

            static int Of(int v) => v;
            static int Of(uint v) => (int)v;
            static int Of(long v) => (int)(v ^ (v >> 32));
            static int Of(ulong v) => (int)(v ^ (v >> 32));
            static int Of(float v) => v != v ? 1 : BitConverter.SingleToInt32Bits(v);
            static int Of(double v) => v != v ? 1 : Of(BitConverter.DoubleToInt64Bits(v));
            static S1 F0(short p0, S1 p1)
            {
                unchecked
                {
                    S0 s0 = MakeS0((int)(((int)((uint)(M[(p0 & 31)]) / ((uint)(p0) | 1u)))), 45);
                    S1 s1 = p1;
                    int v2 = (int)((-(int)(p0)));
                    uint v3 = (uint)(M[((int)p0 + 1) & 31] * 4);
                    int v4 = (int)(M[((int)p0 + 2) & 31] * 2);
                    long v5 = (long)(M[((int)v2 + 3) & 31] * 7);
                    byte v6 = (byte)(((int)((uint)(v3) / ((uint)(v5) | 1u))));
                    short v7 = (short)(((short)(18) * (short)(v5)));
                    byte v8 = (byte)(v2);
                    float v9 = (float)(M[((int)v5 + 7) & 31] * 3);
                        for (int j11 = 0; j11 < 5; j11++)
                        {
                            v2 = (int)(((int)(v7) >> ((int)(((int)(j11) | (int)(v3))) & 7)));
                            if ((long)(((long)(v4) * (int)(0))) == (long)(((long)(p0) * (int)(145))))
                            {
                                v8 += (byte)(((int)((j11 + v8)) >>> ((int)(28) & 15)));
                            }
                            else
                            {
                                v8 = (byte)(((byte)(((int)(v3) * (int)(60))) * (byte)(j11)));
                            }
                        }
                        for (byte w12 = (byte)(((int)(34) | (int)(v3))); w12 > 0; w12 >>= 1)
                        {
                            v6 += (byte)(w12 % 3);
                        }
                        for (int j13 = 0; j13 < 2; j13++)
                        {
                            p0 = (short)(v8);
                        }
                        for (int j14 = 0; j14 < 4; j14++)
                        {
                            v3 *= (uint)(((byte)((v4 - 121)) * (byte)(M[(p0 & 31)])));
                            v8 = (byte)(((int)(j14) & (int)(((int)(((byte)(v6) % 22)) >> ((int)(7) & 31)))));
                        }
                        for (byte w15 = (byte)(((int)(22) & (int)(W[7]))); w15 > 0; w15 >>= 1)
                        {
                            v2 += (int)(w15 % 3);
                        }
                        v3 = (uint)(((int)((uint)(((float)((v9 / ((float)3 + Math.Abs((float)(v8))))) >= (float)((v9 + v9)) ? (int)(((short)(M[(v3 & 31)]) * (short)(279))) : (int)((v6 + 172)))) % ((uint)(((int)(((int)(v6) << 5)) & (int)(((short)(v2) * (short)(v2))))) | 1u))));
                        v8 = (byte)((((int)(v8) << 9) - ((int)((uint)(v8) % ((uint)(v4) | 1u)))));
                        v7 = (short)((-(int)(((int)((v2 + H[2])) << ((int)(((byte)(p0) * (byte)(v6))) & 7)))));
                        v7 = (short)(v6);
                    int h = 7;
                    h = h * 31 + Of(v2);
                    h = h * 31 + Of(v3);
                    h = h * 31 + Of(v4);
                    h = h * 31 + Of(v5);
                    h = h * 31 + Of(v6);
                    h = h * 31 + Of(v7);
                    h = h * 31 + Of(v8);
                    h = h * 31 + Of(v9);
                    h ^= HashS1(p1);
                    h ^= HashS0(s0);
                    h ^= HashS1(s1);
                    S1 made = s1;
                    made.F0 = (short)h;
                    return made;
                }
            }

            static uint F1(float p0, int p1)
            {
                unchecked
                {
                    S0 s16 = MakeS0((int)(((byte)(p1) * (byte)(p1))), 45);
                    S1 s17 = MakeS1((int)(((int)(p1) << 1)), 21);
                    Span<byte> q18 = stackalloc byte[16];
                    for (int i = 0; i < 16; i++) q18[i] = (byte)(p0 * i + 106);
                    sbyte v19 = (sbyte)(((byte)(p1) * (byte)(p1)));
                    float v20 = (float)((p0 * (float)68.25f));
                    byte v21 = (byte)(((sbyte)(q18[6]) * 41));
                    int v22 = (int)(M[((int)v19 + 3) & 31] * 5);
                    sbyte v23 = (sbyte)(M[((int)v22 + 4) & 31] * 6);
                    short v24 = (short)(M[((int)v19 + 5) & 31] * 2);
                    sbyte v25 = (sbyte)(((int)(p1) >> ((int)(209) & 31)));
                    uint v26 = (uint)(M[((int)v19 + 7) & 31] * 6);
                    uint v27 = (uint)(M[((int)v19 + 8) & 31] * 1);
                    sbyte v28 = (sbyte)(((int)((uint)(v26) / ((uint)(p1) | 1u))));
                    sbyte v29 = (sbyte)((-(int)(p1)));
                    short v30 = (short)(((int)(v29) * (int)(94)));
                    long v31 = (long)(M[((int)v22 + 12) & 31] * 3);
                    int v32 = (int)(((int)(v22) ^ (int)(v27)));
                    int v33 = (int)(((int)((uint)(v29) % ((uint)(101) | 1u))));
                    for (int i34 = 0; i34 < 4; i34++)
                    {
                        for (int j35 = 0; j35 < 4; j35++)
                        {
                            if ((int)(((int)(v25) * (int)(M[(v32 & 31)]))) <= (int)(((byte)(q18[1]) * (byte)(H[2]))))
                            {
                                {
                                    var m36 = (byte)((byte)((~(int)(v19))) * (byte)((j35 + M[(v29 & 31)])));
                                    M[(((int)(v26) * (int)(p1))) & 31] = m36;
                                    W[2] = (int)(((int)(s16.F6) >>> ((int)(v31) & 7)));
                                    v24 = (short)(m36 * 2 + ((sbyte)(((int)(v30) * (int)(s16.F7))) >= (sbyte)((-(int)(H[5]))) ? (int)(p1) : (int)(v26)));
                                }
                            }
                            else
                            {
                                v33 = (int)(v22);
                            }
                        }
                        for (int j37 = 0; j37 < 2; j37++)
                        {
                            if ((short)((v28 + v29)) >= (short)(((int)((uint)(v24) / ((uint)(v31) | 1u)))))
                            {
                                v29 = (sbyte)(((byte)(((byte)(W[1]) * (byte)(((byte)(v32) * (byte)(201))))) * (byte)(((int)(((sbyte)(216) * 7)) >> 9))));
                                s17 = F0((short)(((byte)(j37) * (byte)(30))), s17);
                            }
                        }
                        p1 = (int)(((int)(((int)(H[3]) >>> ((int)(((uint)(((int)(v19) << ((int)(80) & 15))) != (uint)(((int)(v28) >> 8)) ? (int)(H[7]) : (int)(199))) & 15))) << 1));
                        v21 = (byte)(((byte)(((int)(v19) * (int)(v30))) * (byte)(((byte)(p1) / 38))));
                        if ((short)(((sbyte)(v23) * 23)) >= (short)(v22))
                        {
                            {
                                var m38 = (byte)((byte)(((int)(v33) * (int)(v32))) * (byte)(((int)(W[1]) >> 7)));
                                M[(((byte)(M[(v19 & 31)]) * (byte)(v30))) & 31] = m38;
                                W[3] = (int)(((int)(((int)(v24) * (int)(223))) >> ((int)(((byte)(M[(v19 & 31)]) * (byte)(q18[15]))) & 31)));
                                v32 = (int)(m38 * 4 + ((int)(p1) * (int)(v29)));
                            }
                        }
                        else
                        {
                            s17 = F0((short)(279), s17);
                        }
                        for (int j39 = 0; j39 < 4; j39++)
                        {
                            if ((sbyte)(((int)(M[(v19 & 31)]) << ((int)(156) & 31))) >= (sbyte)(((int)(W[2]) & (int)(v19))))
                            {
                                v24 = (short)(((int)(((sbyte)(((int)((uint)(v30) / ((uint)(v32) | 1u)))) * 7)) * (int)(i34)));
                            }
                            else
                            {
                                v28 = (sbyte)(((byte)(((short)(((int)(j39) * (int)(153))) * (short)(((int)(v32) << 10)))) * (byte)(((short)(((byte)(v29) * (byte)(v28))) * (short)(((short)(s16.F0) * (short)(v26)))))));
                            }
                            p0 = (float)((p0 * ((p0 * (float)(q18[5])) + ((float)-1.54f * p0))));
                        }
                        s16.F0 = (int)(v26);
                        for (int j40 = 0; j40 < 4; j40++)
                        {
                            v30 = (short)((((float)((v20 - v20)) >= (float)((float)243.20f) ? (int)(j40) : (int)(M[(p1 & 31)])) - ((int)(((short)(M[(v28 & 31)]) * (short)(M[(v30 & 31)]))) <= (int)(((byte)(v27) * (byte)(W[3]))) ? (int)(v23) : (int)(v26))));
                            if ((long)(((long)(v26) * (int)(s17.F1))) != (long)(((short)(j40) * (short)(v33))))
                            {
                                v22 = (int)(M[(v23 & 31)]);
                                W[(((int)(v26) ^ (int)(v33))) & 7] = (int)(((byte)(((byte)(i34) % 3)) * (byte)(v29)));
                            }
                        }
                    }
                    int h = 7;
                    h = h * 31 + Of(v19);
                    h = h * 31 + Of(v20);
                    h = h * 31 + Of(v21);
                    h = h * 31 + Of(v22);
                    h = h * 31 + Of(v23);
                    h = h * 31 + Of(v24);
                    h = h * 31 + Of(v25);
                    h = h * 31 + Of(v26);
                    h = h * 31 + Of(v27);
                    h = h * 31 + Of(v28);
                    h = h * 31 + Of(v29);
                    h = h * 31 + Of(v30);
                    h = h * 31 + Of(v31);
                    h = h * 31 + Of(v32);
                    h = h * 31 + Of(v33);
                    foreach (var x in q18) h = h * 31 + x;
                    h ^= HashS0(s16);
                    h ^= HashS1(s17);
                    return (uint)h;
                }
            }

            static int F2(int p0)
            {
                unchecked
                {
                    sbyte v41 = (sbyte)(M[((int)p0 + 0) & 31] * 1);
                    uint v42 = (uint)(M[((int)v41 + 1) & 31] * 7);
                    sbyte v43 = (sbyte)(M[((int)v41 + 2) & 31] * 9);
                    int v44 = (int)(((short)(H[4]) * (short)(v42)));
                    long v45 = (long)((50 + v43));
                    float v46 = (float)(M[((int)v41 + 5) & 31] * 7);
                    uint v47 = (uint)(M[((int)p0 + 6) & 31] * 7);
                    sbyte v48 = (sbyte)(((int)(v45) ^ (int)(v47)));
                    uint v49 = (uint)((169 + H[7]));
                    long v50 = (long)(M[((int)v43 + 9) & 31] * 7);
                    float v51 = (float)(((float)-47.82f + (float)-20.3f));
                    sbyte v52 = (sbyte)(((sbyte)(79) * 52));
                    sbyte v53 = (sbyte)(M[((int)v49 + 12) & 31] * 9);
                    short v54 = (short)(M[((int)v43 + 13) & 31] * 4);
                    float v55 = (float)(M[((int)v41 + 14) & 31] * 6);
                    sbyte v56 = (sbyte)(M[((int)v54 + 15) & 31] * 9);
                    float v57 = (float)(M[((int)v43 + 16) & 31] * 1);
                    uint v58 = (uint)(M[((int)v48 + 17) & 31] * 5);
                    short v59 = (short)((v58 + W[6]));
                    sbyte v60 = (sbyte)((v50 + 106));
                    long v61 = (long)(M[((int)v42 + 20) & 31] * 9);
                    sbyte v62 = (sbyte)(((int)(210) * (int)(v52)));
                    for (int i63 = 0; i63 < 6; i63++)
                    {
                        for (int j64 = 0; j64 < 3; j64++)
                        {
                            {
                                var m65 = (byte)((byte)((v48 + 125)) * (byte)(((byte)(v50) % 8)));
                                M[(((int)(v62) * (int)(M[(v53 & 31)]))) & 31] = m65;
                                W[7] = (int)(v61);
                                v54 = (short)(m65 * 2 + ((sbyte)(v48) * 22));
                            }
                            if ((uint)(v49) == (uint)(27))
                            {
                                v45 = (long)(((byte)(((byte)(H[7]) * (byte)(H[6]))) % 39));
                            }
                            else
                            {
                                v47 = (uint)(((int)((uint)((((byte)(j64) * (byte)(v41)) - (-(int)(v59)))) % ((uint)(((int)(((short)(v49) * (short)(p0))) ^ (int)(((sbyte)(v53) * 20)))) | 1u))));
                            }
                        }
                        {
                            var m66 = (byte)((byte)(((int)(v60) & (int)(v60))) * (byte)(241));
                            M[(((byte)(v52) * (byte)(v52))) & 31] = m66;
                            W[5] = (int)(((byte)((i63 - v53)) * (byte)((~(int)(v56)))));
                            v50 = (long)(m66 * 6 + ((long)(v42) | (long)(288)));
                        }
                        {
                            var m67 = (byte)((byte)(((short)(v42) * (short)(v42))) * (byte)(((short)(((int)((uint)(i63) % ((uint)(v49) | 1u)))) <= (short)(((int)((uint)(v44) / ((uint)(H[5]) | 1u)))) ? (int)(v43) : (int)(166))));
                            M[((M[(v47 & 31)] - i63)) & 31] = m67;
                            W[4] = (int)((85 + ((int)(H[3]) >> ((int)(246) & 7))));
                            p0 = (int)(m67 * 6 + (i63 + 152));
                        }
                        v60 = (sbyte)(((int)(((short)(((int)(v48) ^ (int)(141))) * (short)(((sbyte)(M[(v60 & 31)]) * 12)))) >> ((int)(((byte)(((int)(v47) >> 10)) / 7)) & 7)));
                    }
                    int h = 7;
                    h = h * 31 + Of(v41);
                    h = h * 31 + Of(v42);
                    h = h * 31 + Of(v43);
                    h = h * 31 + Of(v44);
                    h = h * 31 + Of(v45);
                    h = h * 31 + Of(v46);
                    h = h * 31 + Of(v47);
                    h = h * 31 + Of(v48);
                    h = h * 31 + Of(v49);
                    h = h * 31 + Of(v50);
                    h = h * 31 + Of(v51);
                    h = h * 31 + Of(v52);
                    h = h * 31 + Of(v53);
                    h = h * 31 + Of(v54);
                    h = h * 31 + Of(v55);
                    h = h * 31 + Of(v56);
                    h = h * 31 + Of(v57);
                    h = h * 31 + Of(v58);
                    h = h * 31 + Of(v59);
                    h = h * 31 + Of(v60);
                    h = h * 31 + Of(v61);
                    h = h * 31 + Of(v62);
                    return (int)h;
                }
            }

            static byte F3(int p0, int p1, S1 p2, S0 p3, S0 p4)
            {
                unchecked
                {
                    S1 s68 = MakeS1((int)(213), 15);
                    Span<int> q69 = stackalloc int[8];
                    for (int i = 0; i < 8; i++) q69[i] = (int)Of(p1) * i + 1761;
                    Span<byte> q70 = stackalloc byte[16];
                    for (int i = 0; i < 16; i++) q70[i] = (byte)(p0 * i + 28);
                    short v71 = (short)(((int)(H[3]) | (int)(p0)));
                    int v72 = (int)(s68.F5);
                    int v73 = (int)(((byte)(p0) * (byte)(p1)));
                    sbyte v74 = (sbyte)(((int)((uint)(56) % ((uint)(p0) | 1u))));
                    sbyte v75 = (sbyte)(M[((int)v72 + 4) & 31] * 1);
                    uint v76 = (uint)(((short)(v74) * (short)(M[(v75 & 31)])));
                    uint v77 = (uint)(M[((int)v74 + 6) & 31] * 4);
                    int v78 = (int)(M[((int)p1 + 7) & 31] * 3);
                    long v79 = (long)(M[((int)p0 + 8) & 31] * 8);
                    sbyte v80 = (sbyte)(((int)(v74) * (int)(46)));
                    float v81 = (float)(((float)17.72f * (float)193.63f));
                    short v82 = (short)(((int)(49) ^ (int)(W[7])));
                    uint v83 = (uint)((v78 - v79));
                    short v84 = (short)(M[((int)v77 + 13) & 31] * 7);
                    for (int i85 = 0; i85 < 6; i85++)
                    {
                        v80 = (sbyte)(((M[(v82 & 31)] + ((short)(i85) * (short)(125))) + ((byte)(((sbyte)(p0) * 11)) * (byte)(((byte)(v83) * (byte)(v77))))));
                        L[((-(int)(i85))) & 3] = (long)(((byte)(((byte)(v71) * (byte)(p0))) * (byte)(((sbyte)(v76) * 45))));
                        v74 += (sbyte)Of(F2((int)((-(int)(v75)))));
                        if ((int)((p0 + v83)) <= (int)(v84))
                        {
                            p0 = (int)((H[7] + ((byte)(v73) % 12)));
                        }
                        else
                        {
                            v82 ^= (short)(216);
                        }
                        for (int j86 = 0; j86 < 3; j86++)
                        {
                            for (byte w87 = (byte)(((int)(v83) >> 9)); w87 > 0; w87 >>= 1)
                            {
                                v82 += (short)(w87 % 3);
                            }
                        }
                        v78 = (int)(((byte)(v83) * (byte)((((byte)(v79) * (byte)(q70[12])) + q70[0]))));
                        if ((int)(((byte)(q70[1]) % 12)) <= (int)((v79 + v74)))
                        {
                            if ((int)((i85 + 268)) != (int)(((int)(211) >> 2)))
                            {
                                v78 = (int)(((byte)(((sbyte)(((int)((uint)(p3.F0) / ((uint)(v77) | 1u)))) * 53)) * (byte)(((byte)(((int)(v83) >>> ((int)(v84) & 31))) * (byte)(((int)((uint)(q70[14]) / ((uint)(i85) | 1u))))))));
                            }
                            else
                            {
                                v71 = (short)(((int)((uint)(((short)((~(int)(v79))) * (short)(((short)(v83) * (short)(q70[11]))))) % ((uint)(((byte)(((int)(59) >> 3)) * (byte)(M[(v78 & 31)]))) | 1u))));
                            }
                        }
                        else
                        {
                            v74 = (sbyte)(((int)((uint)((W[5] + i85)) % ((uint)((v71 + v84)) | 1u))));
                        }
                    }
                    int h = 7;
                    h = h * 31 + Of(v71);
                    h = h * 31 + Of(v72);
                    h = h * 31 + Of(v73);
                    h = h * 31 + Of(v74);
                    h = h * 31 + Of(v75);
                    h = h * 31 + Of(v76);
                    h = h * 31 + Of(v77);
                    h = h * 31 + Of(v78);
                    h = h * 31 + Of(v79);
                    h = h * 31 + Of(v80);
                    h = h * 31 + Of(v81);
                    h = h * 31 + Of(v82);
                    h = h * 31 + Of(v83);
                    h = h * 31 + Of(v84);
                    foreach (var x in q70) h = h * 31 + x;
                    foreach (var x in q69) h = h * 31 + x;
                    h ^= HashS1(p2);
                    h ^= HashS0(p3);
                    h ^= HashS0(p4);
                    h ^= HashS1(s68);
                    return (byte)h;
                }
            }

            static void Main()
            {
                int hash = 0;
                for (int k = input; k < input + 4; k++)
                {
                    hash = hash * 31 + HashS1(F0((short)Seeds[(k * 3 + 11) & 15], MakeS1(Seeds[(k + 11) & 15], k)));
                    Console.WriteLine(hash);
                    hash = hash * 31 + Of(F1((float)Seeds[(k * 3 + 4) & 15], (int)Seeds[(k * 1 + 0) & 15]));
                    Console.WriteLine(hash);
                    hash = hash * 31 + Of(F2((int)Seeds[(k * 4 + 12) & 15]));
                    Console.WriteLine(hash);
                    hash = hash * 31 + Of(F3((int)Seeds[(k * 3 + 7) & 15], (int)Seeds[(k * 2 + 14) & 15], MakeS1(Seeds[(k + 5) & 15], k), MakeS0(Seeds[(k + 3) & 15], k), MakeS0(Seeds[(k + 15) & 15], k)));
                    Console.WriteLine(hash);
                }

                foreach (var b in M) hash = hash * 31 + b;
                foreach (var h in H) hash = hash * 31 + h;
                foreach (var w in W) hash = hash * 31 + w;
                foreach (var l in L) hash = hash * 31 + Of(l);
                Console.WriteLine(hash);
            }

            static S0 MakeS0(int a, int b)
            {
                S0 s = default;
                s.F0 = (int)(a * 1 + b * 1);
                s.F1 = (byte)(a * 4 + b * 2);
                s.F2 = (ulong)(a * 7 + b * 3);
                s.F3 = (byte)(a * 10 + b * 4);
                s.F4 = (sbyte)(a * 13 + b * 5);
                s.F5 = (byte)(a * 16 + b * 6);
                s.F6 = (byte)(a * 19 + b * 7);
                s.F7 = (ushort)(a * 22 + b * 8);
                s.F8 = (byte)(a * 25 + b * 9);
                s.F9 = (long)(a * 28 + b * 10);
                return s;
            }

            static int HashS0(in S0 s)
            {
                int h = 17;
                h = h * 31 + Of(s.F0);
                h = h * 31 + Of(s.F1);
                h = h * 31 + Of(s.F2);
                h = h * 31 + Of(s.F3);
                h = h * 31 + Of(s.F4);
                h = h * 31 + Of(s.F5);
                h = h * 31 + Of(s.F6);
                h = h * 31 + Of(s.F7);
                h = h * 31 + Of(s.F8);
                h = h * 31 + Of(s.F9);
                return h;
            }

            static S1 MakeS1(int a, int b)
            {
                S1 s = default;
                s.F0 = (short)(a * 1 + b * 1);
                s.F1 = (int)(a * 4 + b * 2);
                s.F2 = (short)(a * 7 + b * 3);
                s.F3 = (uint)(a * 10 + b * 4);
                s.F4 = (int)(a * 13 + b * 5);
                s.F5 = (ushort)(a * 16 + b * 6);
                s.F6 = (int)(a * 19 + b * 7);
                s.F7 = (sbyte)(a * 22 + b * 8);
                s.F8 = (int)(a * 25 + b * 9);
                s.F9 = (ushort)(a * 28 + b * 10);
                s.F10 = (sbyte)(a * 31 + b * 11);
                s.F11 = (sbyte)(a * 34 + b * 12);
                s.F12 = (ulong)(a * 37 + b * 13);
                s.F13 = (ushort)(a * 40 + b * 14);
                s.F14 = (float)(a * 43 + b * 15);
                return s;
            }

            static int HashS1(in S1 s)
            {
                int h = 17;
                h = h * 31 + Of(s.F0);
                h = h * 31 + Of(s.F1);
                h = h * 31 + Of(s.F2);
                h = h * 31 + Of(s.F3);
                h = h * 31 + Of(s.F4);
                h = h * 31 + Of(s.F5);
                h = h * 31 + Of(s.F6);
                h = h * 31 + Of(s.F7);
                h = h * 31 + Of(s.F8);
                h = h * 31 + Of(s.F9);
                h = h * 31 + Of(s.F10);
                h = h * 31 + Of(s.F11);
                h = h * 31 + Of(s.F12);
                h = h * 31 + Of(s.F13);
                h = h * 31 + Of(s.F14);
                return h;
            }

        }
        """;

    /// <summary>Another (shp354).</summary>
    public const string Shp354 = """
        using System;

        struct S0
        {
            public byte F0;
            public int F1;
            public int F2;
            public ulong F3;
            public int F4;
            public uint F5;
            public short F6;
            public ulong F7;
        }

        struct S1
        {
            public uint F0;
            public ulong F1;
        }

        class Program
        {
            static volatile int input = 1;
            static readonly int[] Seeds = { 0, 1, 7, 100, 127, 128, 200, 255, -1, 2147483647, -2147483648, 65535, -32768, 40000, -129, 300 };
            static readonly byte[] M = new byte[32];
            static readonly short[] H = new short[8];
            static readonly int[] W = new int[8];
            static readonly long[] L = new long[4];

            static int Of(int v) => v;
            static int Of(uint v) => (int)v;
            static int Of(long v) => (int)(v ^ (v >> 32));
            static int Of(ulong v) => (int)(v ^ (v >> 32));
            static int Of(float v) => v != v ? 1 : BitConverter.SingleToInt32Bits(v);
            static int Of(double v) => v != v ? 1 : Of(BitConverter.DoubleToInt64Bits(v));
            static int F0(int p0, sbyte p1, S1 p2, S0 p3, int p4)
            {
                unchecked
                {
                    S0 s0 = p3;
                    S1 s1 = p2;
                    byte v2 = (byte)(M[((int)p0 + 0) & 31] * 1);
                    byte v3 = (byte)(M[((int)p1 + 1) & 31] * 7);
                    uint v4 = (uint)(((short)(p0) * (short)(58)));
                    byte v5 = (byte)((H[6] + M[(v3 & 31)]));
                    int v6 = (int)(((int)((uint)(M[(v2 & 31)]) % ((uint)(p3.F2) | 1u))));
                    short v7 = (short)(((byte)(263) * (byte)(p3.F6)));
                    byte v8 = (byte)(M[((int)v3 + 6) & 31] * 7);
                    uint v9 = (uint)(M[((int)v5 + 7) & 31] * 5);
                    int v10 = (int)(v6);
                    int v11 = (int)(M[((int)v4 + 9) & 31] * 3);
                    ushort v12 = (ushort)(M[((int)v5 + 10) & 31] * 6);
                    sbyte v13 = (sbyte)(((int)(v8) << 3));
                    int v14 = (int)(((byte)(((sbyte)(v12) * 59)) == (byte)((~(int)(v9))) ? (int)(H[1]) : (int)(v4)));
                    int v15 = (int)(14);
                    for (int i16 = 0; i16 < 3; i16++)
                    {
                        v2 = (byte)(((byte)(((short)((i16 - v13)) >= (short)(((int)((uint)(155) / ((uint)(M[(v9 & 31)]) | 1u)))) ? (int)(v13) : (int)(p4))) * (byte)(((byte)(H[7]) % 14))));
                        v5 = (byte)(((int)(((sbyte)(((int)(i16) >>> ((int)(v8) & 7))) > (sbyte)(((byte)(p4) * (byte)(i16))) ? (int)(v11) : (int)(72))) >> 5));
                        p1 = (sbyte)((((int)((uint)(v15) % ((uint)(v3) | 1u))) - (i16 + v4)));
                        s1 = p2;
                        v8 = (byte)((-(int)(((byte)(232) * (byte)(232)))));
                        v8 = (byte)(((sbyte)(((sbyte)(p3.F4) * 13)) * 17));
                        v13 = (sbyte)(((int)(((int)(((uint)(((byte)(v10) * (byte)(v14))) >= (uint)((v3 + v5)) ? (int)(i16) : (int)(v5))) > (int)(v12) ? (int)(v10) : (int)(v7))) ^ (int)(((int)(v3) << 5))));
                        for (byte w17 = (byte)((M[(v4 & 31)] + p4)); w17 > 0; w17 >>= 1)
                        {
                            v3 += (byte)(w17 % 3);
                        }
                        for (int j18 = 0; j18 < 2; j18++)
                        {
                            v15 -= (int)(((uint)(106) >= (uint)(((int)(v5) | (int)(v15))) ? (int)(((int)(v13) | (int)(v11))) : (int)(M[(v15 & 31)])));
                        }
                    }
                    int h = 7;
                    h = h * 31 + Of(v2);
                    h = h * 31 + Of(v3);
                    h = h * 31 + Of(v4);
                    h = h * 31 + Of(v5);
                    h = h * 31 + Of(v6);
                    h = h * 31 + Of(v7);
                    h = h * 31 + Of(v8);
                    h = h * 31 + Of(v9);
                    h = h * 31 + Of(v10);
                    h = h * 31 + Of(v11);
                    h = h * 31 + Of(v12);
                    h = h * 31 + Of(v13);
                    h = h * 31 + Of(v14);
                    h = h * 31 + Of(v15);
                    h ^= HashS1(p2);
                    h ^= HashS0(p3);
                    h ^= HashS0(s0);
                    h ^= HashS1(s1);
                    return (int)h;
                }
            }

            static sbyte F1(int p0, uint p1, byte p2, S1 p3, sbyte p4)
            {
                unchecked
                {
                    S1 s19 = MakeS1((int)((p2 - p4)), 12);
                    uint v20 = (uint)(M[((int)p0 + 0) & 31] * 5);
                    int v21 = (int)(v20);
                    int v22 = (int)(M[((int)v20 + 2) & 31] * 1);
                    int v23 = (int)(M[((int)v22 + 3) & 31] * 5);
                    uint v24 = (uint)(((int)(p0) << 9));
                    byte v25 = (byte)((271 - 60));
                    short v26 = (short)(((short)(p1) * (short)(46)));
                    ushort v27 = (ushort)((p0 - 23));
                    int v28 = (int)(M[((int)v24 + 8) & 31] * 9);
                    int v29 = (int)(M[((int)v23 + 9) & 31] * 8);
                    uint v30 = (uint)(M[((int)p0 + 10) & 31] * 9);
                    byte v31 = (byte)(M[((int)v21 + 11) & 31] * 9);
                    int v32 = (int)(v27);
                    for (int i33 = 0; i33 < 4; i33++)
                    {
                        if ((int)(((short)(W[6]) * (short)(M[(v23 & 31)]))) >= (int)(p1))
                        {
                            p4 = (sbyte)(v32);
                        }
                        else
                        {
                            for (byte w34 = (byte)((-(int)(v21))); w34 > 0; w34 >>= 1)
                            {
                                v23 += (int)(w34 % 3);
                            }
                        }
                        v25 = (byte)(((byte)((-(int)(p0))) * (byte)(((sbyte)(v32) * 26))));
                        for (int j35 = 0; j35 < 4; j35++)
                        {
                            for (int j36 = 0; j36 < 3; j36++)
                            {
                                v28 = (int)(((sbyte)((((int)(v24) * (int)(v29)) - 190)) * 29));
                            }
                        }
                        v20 -= (uint)((((int)(p4) << ((int)(v30) & 7)) - ((int)(v24) << 4)));
                        v22 = (int)(((byte)((-(int)(((int)(((byte)(W[5]) * (byte)(H[2]))) > (int)(((sbyte)(v21) * 21)) ? (int)(216) : (int)(v24))))) / 21));
                        p0 = (int)(((int)(((byte)(116) * (byte)(i33))) != (int)((v24 + v22)) ? (int)((-(int)((-(int)(i33))))) : (int)(((uint)((v26 + v22)) != (uint)((v21 - W[7])) ? (int)(262) : (int)(v24)))));
                        {
                            var m37 = (byte)((byte)(H[5]) * (byte)(((int)(v32) << ((int)(v20) & 15))));
                            M[(((int)(i33) << 7)) & 31] = m37;
                            W[4] = (int)(((sbyte)(p3.F0) * 22));
                            p4 = (sbyte)(m37 * 6 + ((int)(v28) << 1));
                        }
                        v31 = (byte)(((int)(v20) & (int)(((ushort)(((int)(v29) | (int)(W[1]))) <= (ushort)(((byte)(p4) / 6)) ? (int)(H[2]) : (int)(W[7])))));
                        p0 = (int)(v26);
                    }
                    int h = 7;
                    h = h * 31 + Of(v20);
                    h = h * 31 + Of(v21);
                    h = h * 31 + Of(v22);
                    h = h * 31 + Of(v23);
                    h = h * 31 + Of(v24);
                    h = h * 31 + Of(v25);
                    h = h * 31 + Of(v26);
                    h = h * 31 + Of(v27);
                    h = h * 31 + Of(v28);
                    h = h * 31 + Of(v29);
                    h = h * 31 + Of(v30);
                    h = h * 31 + Of(v31);
                    h = h * 31 + Of(v32);
                    h ^= HashS1(p3);
                    h ^= HashS1(s19);
                    return (sbyte)h;
                }
            }

            static S1 F2(S1 p0, S1 p1)
            {
                unchecked
                {
                    int z = input;
                    S0 s38 = MakeS0((int)(((int)(z) * (int)(133))), 9);
                    S1 s39 = p0;
                    uint v40 = (uint)(z);
                    sbyte v41 = (sbyte)(M[((int)z + 1) & 31] * 6);
                    int v42 = (int)(((short)(v40) * (short)(v40)));
                    short v43 = (short)(M[((int)v42 + 3) & 31] * 5);
                    short v44 = (short)(M[((int)v43 + 4) & 31] * 6);
                    int v45 = (int)(M[((int)v43 + 5) & 31] * 4);
                    sbyte v46 = (sbyte)(M[((int)v43 + 6) & 31] * 8);
                    byte v47 = (byte)(M[((int)v42 + 7) & 31] * 5);
                    for (int i48 = 0; i48 < 2; i48++)
                    {
                        for (byte w49 = (byte)(((short)(v40) * (short)(i48))); w49 > 0; w49 >>= 1)
                        {
                            v41 += (sbyte)(w49 % 3);
                        }
                        v46 = (sbyte)(((byte)(v42) * (byte)(v43)));
                        s39.F1 = (ulong)(((int)(((long)(p0.F0) << ((int)(v40) & 63))) >>> ((int)((~(int)(v40))) & 15)));
                        for (byte w50 = (byte)(((byte)(((int)(v42) << 11)) >= (byte)(((sbyte)(i48) * 20)) ? (int)(i48) : (int)(v43))); w50 > 0; w50 >>= 1)
                        {
                            v46 += (sbyte)(w50 % 3);
                        }
                        z |= (int)(((205 + H[0]) - ((sbyte)(v47) * 23)));
                        for (int j51 = 0; j51 < 5; j51++)
                        {
                            v40 *= (uint)(((byte)(v42) / 24));
                            v42 = (int)(((byte)((((int)(H[0]) >>> ((int)(v47) & 7)) + ((byte)(v42) >= (byte)(((short)(v47) < (short)(((int)(W[3]) ^ (int)(v42))) ? (int)(v43) : (int)(v45))) ? (int)(v41) : (int)(W[3])))) * (byte)(v44)));
                        }
                        z = (int)(((byte)((~(int)(s39.F0))) * (byte)(((byte)(v40) * (byte)(v41)))));
                        v41 = (sbyte)((v41 - ((int)(z) * (int)(v43))));
                        v41 = (sbyte)(((byte)(v46) % 37));
                        v41 *= (sbyte)(((~(int)(v46)) + ((int)(v42) * (int)(v47))));
                    }
                    int h = 7;
                    h = h * 31 + Of(v40);
                    h = h * 31 + Of(v41);
                    h = h * 31 + Of(v42);
                    h = h * 31 + Of(v43);
                    h = h * 31 + Of(v44);
                    h = h * 31 + Of(v45);
                    h = h * 31 + Of(v46);
                    h = h * 31 + Of(v47);
                    h ^= HashS1(p0);
                    h ^= HashS1(p1);
                    h ^= HashS0(s38);
                    h ^= HashS1(s39);
                    S1 made = s39;
                    made.F0 = (uint)h;
                    return made;
                }
            }

            static uint F3(byte p0, sbyte p1, sbyte p2)
            {
                unchecked
                {
                    S0 s52 = MakeS0((int)(p1), 10);
                    S1 s53 = MakeS1((int)(((byte)(s52.F5) * (byte)(p0))), 49);
                    ushort v54 = (ushort)(((byte)(p0) * (byte)(p2)));
                    sbyte v55 = (sbyte)(((int)((uint)(129) / ((uint)(p1) | 1u))));
                    byte v56 = (byte)(((short)(40) * (short)(v55)));
                    short v57 = (short)(M[((int)v56 + 3) & 31] * 2);
                    sbyte v58 = (sbyte)((~(int)(150)));
                    sbyte v59 = (sbyte)(M[((int)p0 + 5) & 31] * 6);
                    sbyte v60 = (sbyte)((v59 + 53));
                    short v61 = (short)(((int)(p0) << 11));
                    int v62 = (int)(223);
                    short v63 = (short)(M[((int)v62 + 9) & 31] * 4);
                    int v64 = (int)((~(int)(128)));
                    int v65 = (int)(((int)(v61) | (int)(v63)));
                    ushort v66 = (ushort)(((short)(v55) * (short)(96)));
                    for (int i67 = 0; i67 < 2; i67++)
                    {
                        p0 += (byte)Of(F0((int)(((int)(v56) << ((int)(v63) & 31))), (sbyte)(((int)(v61) * (int)(W[0]))), s53, s52, (int)(v55)));
                        s53.F1 = (ulong)(((ushort)(((int)((uint)(H[0]) % ((uint)(v59) | 1u)))) == (ushort)(((byte)(i67) * (byte)(i67))) ? (int)(((long)(p0) >>> ((int)(v62) & 63))) : (int)(((long)(130) << ((int)(130) & 63)))));
                        v59 = (sbyte)(((byte)((~(int)(v61))) >= (byte)(((int)(((int)((uint)(v65) / ((uint)(9) | 1u)))) != (int)(((byte)(v55) <= (byte)(((ushort)(((int)((uint)(H[2]) / ((uint)(58) | 1u)))) > (ushort)(i67) ? (int)(v65) : (int)(31))) ? (int)(v58) : (int)(v61))) ? (int)(p2) : (int)(p2))) ? (int)((~(int)(p1))) : (int)(((int)((uint)(p2) / ((uint)(229) | 1u))))));
                        for (int j68 = 0; j68 < 4; j68++)
                        {
                            v60 = (sbyte)(((int)(((int)((uint)(((byte)(M[(v54 & 31)]) * (byte)(W[2]))) % ((uint)((-(int)(v64))) | 1u)))) << 3));
                        }
                        p0 += (byte)Of(F0((int)((277 + v64)), (sbyte)(((byte)(v60) * (byte)(v55))), s53, s52, (int)(v64)));
                    }
                    int h = 7;
                    h = h * 31 + Of(v54);
                    h = h * 31 + Of(v55);
                    h = h * 31 + Of(v56);
                    h = h * 31 + Of(v57);
                    h = h * 31 + Of(v58);
                    h = h * 31 + Of(v59);
                    h = h * 31 + Of(v60);
                    h = h * 31 + Of(v61);
                    h = h * 31 + Of(v62);
                    h = h * 31 + Of(v63);
                    h = h * 31 + Of(v64);
                    h = h * 31 + Of(v65);
                    h = h * 31 + Of(v66);
                    h ^= HashS0(s52);
                    h ^= HashS1(s53);
                    return (uint)h;
                }
            }

            static void Main()
            {
                int hash = 0;
                for (int k = input; k < input + 4; k++)
                {
                    hash = hash * 31 + Of(F0((int)Seeds[(k * 7 + 13) & 15], (sbyte)Seeds[(k * 1 + 5) & 15], MakeS1(Seeds[(k + 12) & 15], k), MakeS0(Seeds[(k + 3) & 15], k), (int)Seeds[(k * 7 + 11) & 15]));
                    Console.WriteLine(hash);
                    hash = hash * 31 + Of(F1((int)Seeds[(k * 7 + 8) & 15], (uint)Seeds[(k * 5 + 11) & 15], (byte)Seeds[(k * 6 + 8) & 15], MakeS1(Seeds[(k + 14) & 15], k), (sbyte)Seeds[(k * 4 + 3) & 15]));
                    Console.WriteLine(hash);
                    hash = hash * 31 + HashS1(F2(MakeS1(Seeds[(k + 3) & 15], k), MakeS1(Seeds[(k + 12) & 15], k)));
                    Console.WriteLine(hash);
                    hash = hash * 31 + Of(F3((byte)Seeds[(k * 5 + 6) & 15], (sbyte)Seeds[(k * 5 + 0) & 15], (sbyte)Seeds[(k * 1 + 0) & 15]));
                    Console.WriteLine(hash);
                }

                foreach (var b in M) hash = hash * 31 + b;
                foreach (var h in H) hash = hash * 31 + h;
                foreach (var w in W) hash = hash * 31 + w;
                foreach (var l in L) hash = hash * 31 + Of(l);
                Console.WriteLine(hash);
            }

            static S0 MakeS0(int a, int b)
            {
                S0 s = default;
                s.F0 = (byte)(a * 1 + b * 1);
                s.F1 = (int)(a * 4 + b * 2);
                s.F2 = (int)(a * 7 + b * 3);
                s.F3 = (ulong)(a * 10 + b * 4);
                s.F4 = (int)(a * 13 + b * 5);
                s.F5 = (uint)(a * 16 + b * 6);
                s.F6 = (short)(a * 19 + b * 7);
                s.F7 = (ulong)(a * 22 + b * 8);
                return s;
            }

            static int HashS0(in S0 s)
            {
                int h = 17;
                h = h * 31 + Of(s.F0);
                h = h * 31 + Of(s.F1);
                h = h * 31 + Of(s.F2);
                h = h * 31 + Of(s.F3);
                h = h * 31 + Of(s.F4);
                h = h * 31 + Of(s.F5);
                h = h * 31 + Of(s.F6);
                h = h * 31 + Of(s.F7);
                return h;
            }

            static S1 MakeS1(int a, int b)
            {
                S1 s = default;
                s.F0 = (uint)(a * 1 + b * 1);
                s.F1 = (ulong)(a * 4 + b * 2);
                return s;
            }

            static int HashS1(in S1 s)
            {
                int h = 17;
                h = h * 31 + Of(s.F0);
                h = h * 31 + Of(s.F1);
                return h;
            }

        }
        """;

    /// <summary>
    /// A generated program LLVM's assembly loses a product in where the repair cannot put it right: built the slower
    /// way, without LLVM's register coalescer, with the note (refused before 3c4f2f1c, shp310).
    /// </summary>
    public const string Shp310 = """
        using System;

        class Program
        {
            static volatile int input = 1;
            static readonly int[] Seeds = { 0, 1, 7, 100, 127, 128, 200, 255, -1, 2147483647, -2147483648, 65535, -32768, 40000, -129, 300 };
            static readonly byte[] M = new byte[32];
            static readonly short[] H = new short[8];
            static readonly int[] W = new int[8];
            static readonly long[] L = new long[4];

            static int Of(int v) => v;
            static int Of(uint v) => (int)v;
            static int Of(long v) => (int)(v ^ (v >> 32));
            static int Of(ulong v) => (int)(v ^ (v >> 32));
            static int Of(float v) => v != v ? 1 : BitConverter.SingleToInt32Bits(v);
            static int Of(double v) => v != v ? 1 : Of(BitConverter.DoubleToInt64Bits(v));
            static byte F0(int p0, uint p1, uint p2)
            {
                unchecked
                {
                    int v0 = (int)(M[((int)p0 + 0) & 31] * 7);
                    int v1 = (int)(p2);
                    int v2 = (int)(((byte)(v0) * (byte)(82)));
                    int v3 = (int)(M[(v1 & 31)]);
                    short v4 = (short)(((uint)((84 + H[7])) > (uint)(((int)(W[5]) >>> ((int)(v0) & 7))) ? (int)(86) : (int)(p1)));
                    byte v5 = (byte)(p0);
                    int v6 = (int)(M[((int)v1 + 6) & 31] * 3);
                    short v7 = (short)((v0 + v3));
                    short v8 = (short)(M[((int)v1 + 8) & 31] * 2);
                    short v9 = (short)(((short)(v6) * (short)(W[6])));
                    int v10 = (int)(M[((int)p1 + 10) & 31] * 8);
                    int v11 = (int)(M[((int)v7 + 11) & 31] * 3);
                    int v12 = (int)(((byte)(p1) * (byte)(10)));
                    int v13 = (int)(M[((int)v2 + 13) & 31] * 3);
                    int v14 = (int)(M[((int)v9 + 14) & 31] * 6);
                    for (int i15 = 0; i15 < 4; i15++)
                    {
                        v9 = (short)(v10);
                        v7 = (short)(((int)((uint)(((short)(((short)(221) * (short)(v8))) * (short)(100))) % ((uint)(249) | 1u))));
                        W[((v10 + v0)) & 7] = (int)(((byte)(177) * (byte)(i15)));
                        v11 |= (int)(i15);
                        for (int j16 = 0; j16 < 3; j16++)
                        {
                            v0 ^= (int)((((int)(v4) << 5) - ((int)(v14) >>> ((int)(v7) & 31))));
                        }
                        for (int j17 = 0; j17 < 2; j17++)
                        {
                            v5 = (byte)(((byte)(((int)((v6 - 54)) >>> ((int)(((int)(111) << ((int)(H[7]) & 31))) & 7))) * (byte)((~(int)(((byte)(263) * (byte)(v7)))))));
                            v0 -= (int)(((H[3] + M[(v1 & 31)]) + (v12 - p2)));
                        }
                        for (byte w18 = (byte)(((sbyte)(v1) * 51)); w18 > 0; w18 >>= 1)
                        {
                            v7 += (short)(w18 % 3);
                        }
                        if ((int)(((int)((uint)(102) / ((uint)(v5) | 1u)))) >= (int)(((int)(v0) ^ (int)(W[2]))))
                        {
                            if ((short)(((int)(11) >> ((int)(v3) & 31))) != (short)(((int)(H[1]) >>> ((int)(v6) & 15))))
                            {
                                p1 = (uint)(v1);
                                {
                                    var m19 = (byte)((byte)(((int)((uint)(v11) / ((uint)(v0) | 1u)))) * (byte)(W[0]));
                                    M[(((int)(288) >> 8)) & 31] = m19;
                                    W[6] = (int)((((int)(M[(v12 & 31)]) << ((int)(M[(p1 & 31)]) & 31)) + ((sbyte)(H[2]) * 7)));
                                    v9 = (short)(m19 * 8 + ((int)(i15) | (int)(M[(v10 & 31)])));
                                }
                            }
                            if ((short)(v1) <= (short)(((int)(v0) * (int)(i15))))
                            {
                                p2 = (uint)(((int)((((sbyte)(v13) * 25) - ((int)(v12) >> 2))) << 1));
                            }
                            else
                            {
                                v4 = (short)(((int)((uint)(((int)(((int)(M[(v10 & 31)]) & (int)(42))) > (int)(((byte)(v11) * (byte)(54))) ? (int)((-(int)(i15))) : (int)(((short)(M[(v9 & 31)]) * (short)(v6))))) % ((uint)(v6) | 1u))));
                            }
                        }
                        v14 = (int)(i15);
                    }
                    int h = 7;
                    h = h * 31 + Of(v0);
                    h = h * 31 + Of(v1);
                    h = h * 31 + Of(v2);
                    h = h * 31 + Of(v3);
                    h = h * 31 + Of(v4);
                    h = h * 31 + Of(v5);
                    h = h * 31 + Of(v6);
                    h = h * 31 + Of(v7);
                    h = h * 31 + Of(v8);
                    h = h * 31 + Of(v9);
                    h = h * 31 + Of(v10);
                    h = h * 31 + Of(v11);
                    h = h * 31 + Of(v12);
                    h = h * 31 + Of(v13);
                    h = h * 31 + Of(v14);
                    return (byte)h;
                }
            }

            static int F1(byte p0, uint p1, uint p2, byte p3, int p4)
            {
                unchecked
                {
                    short v20 = (short)(M[((int)p1 + 0) & 31] * 6);
                    int v21 = (int)(M[((int)p0 + 1) & 31] * 4);
                    int v22 = (int)(((int)(32) >> ((int)(p3) & 31)));
                    short v23 = (short)(((int)(v20) & (int)(p3)));
                    short v24 = (short)(M[((int)p4 + 4) & 31] * 8);
                    int v25 = (int)(v23);
                    byte v26 = (byte)(((byte)(170) * (byte)(101)));
                    short v27 = (short)(((int)((uint)(W[0]) % ((uint)(v20) | 1u))));
                    int v28 = (int)(((byte)(H[7]) != (byte)(v23) ? (int)(W[2]) : (int)(v24)));
                    short v29 = (short)((M[(p1 & 31)] + p4));
                    int v30 = (int)(M[((int)v27 + 10) & 31] * 2);
                    byte v31 = (byte)(13);
                    int v32 = (int)(M[((int)p2 + 12) & 31] * 3);
                    int v33 = (int)(M[((int)v22 + 13) & 31] * 5);
                    short v34 = (short)(M[((int)v26 + 14) & 31] * 6);
                    int v35 = (int)(((int)(p0) << 8));
                    int v36 = (int)(v35);
                    int v37 = (int)(((int)(v36) & (int)(275)));
                    uint v38 = (uint)(M[((int)v27 + 18) & 31] * 7);
                    int v39 = (int)(M[((int)v23 + 19) & 31] * 8);
                    short v40 = (short)(v27);
                    uint v41 = (uint)(((int)((uint)(H[2]) % ((uint)(209) | 1u))));
                    int v42 = (int)(((int)(v38) >>> ((int)(v35) & 15)));
                    for (int i43 = 0; i43 < 3; i43++)
                    {
                        for (int j44 = 0; j44 < 4; j44++)
                        {
                            if ((int)(((short)(((byte)(p4) / 18)) <= (short)((v25 + p1)) ? (int)(190) : (int)(v30))) < (int)(((short)(((int)(46) >> ((int)(v21) & 31))) == (short)(v25) ? (int)(H[0]) : (int)(v32))))
                            {
                                {
                                    var m45 = (byte)((byte)(((byte)(v29) * (byte)(v39))) * (byte)(((int)(v42) ^ (int)(v20))));
                                    M[((v27 + M[(p2 & 31)])) & 31] = m45;
                                    W[7] = (int)(((sbyte)(((byte)(H[3]) % 22)) * 9));
                                    v28 = (int)(m45 * 7 + ((byte)(v41) * (byte)(213)));
                                }
                                v36 = (int)(((short)(((sbyte)(v27) * 31)) * (short)(((int)(M[(p3 & 31)]) * (int)(p2)))));
                            }
                        }
                        v35 ^= (int)(((byte)(((short)(p0) * (short)(168))) * (byte)((0 + W[0]))));
                        v41 ^= (uint)(((~(int)(v24)) - ((byte)(v32) * (byte)(v36))));
                        if ((uint)(((int)((uint)(v26) % ((uint)(v39) | 1u)))) == (uint)((193 - v38)))
                        {
                            for (int j46 = 0; j46 < 4; j46++)
                            {
                                v41 = (uint)(22);
                                {
                                    var m47 = (byte)((byte)(((int)(W[1]) | (int)(v36))) * (byte)(((int)(v23) >> 5)));
                                    M[(((int)(v32) * (int)(v42))) & 31] = m47;
                                    W[1] = (int)(((short)(208) * (short)(((byte)(v32) / 2))));
                                    v26 = (byte)(m47 * 2 + ((int)(j46) >> ((int)(p1) & 31)));
                                }
                            }
                        }
                        else
                        {
                            if ((int)(W[5]) >= (int)(((byte)(v26) * (byte)(v24))))
                            {
                                p3 = (byte)(v21);
                                {
                                    var m48 = (byte)((byte)(((short)(p0) * (short)(W[4]))) * (byte)(((int)((uint)(W[7]) % ((uint)(W[7]) | 1u)))));
                                    M[(((int)(17) >>> ((int)(50) & 15))) & 31] = m48;
                                    W[0] = (int)(((int)(v26) < (int)(((sbyte)(v30) * 37)) ? (int)(((int)(p0) * (int)(180))) : (int)((v38 + 295))));
                                    v35 = (int)(m48 * 3 + p3);
                                }
                            }
                        }
                        for (int j49 = 0; j49 < 2; j49++)
                        {
                            if ((short)(((short)(v29) * (short)(v22))) == (short)(233))
                            {
                                v31 = (byte)(((int)(((short)(((short)(H[0]) * (short)(v38))) > (short)(((short)(v28) * (short)(v37))) ? (int)(((uint)(((int)(v21) * (int)(v24))) != (uint)(((short)(v41) * (short)(p3))) ? (int)(v37) : (int)(j49))) : (int)((v39 - v30)))) ^ (int)(((byte)((v36 + v27)) >= (byte)((M[(v21 & 31)] + v28)) ? (int)(v32) : (int)(((byte)(226) / 39))))));
                            }
                            else
                            {
                                {
                                    var m50 = (byte)((byte)(((sbyte)(p0) * 25)) * (byte)((~(int)(p3))));
                                    M[(295) & 31] = m50;
                                    W[6] = (int)(((int)(((int)(((int)((W[3] + v31)) == (int)(((byte)(i43) * (byte)(j49))) ? (int)(H[3]) : (int)(v20))) != (int)(((byte)(p3) % 24)) ? (int)(111) : (int)(190))) >= (int)(((byte)(p0) * (byte)(p3))) ? (int)(((sbyte)(v33) * 24)) : (int)(v27)));
                                    v40 = (short)(m50 * 9 + v38);
                                }
                            }
                        }
                        v32 = (int)(((byte)(((byte)(266) * (byte)(i43))) * (byte)((p1 + i43))));
                    }
                    int h = 7;
                    h = h * 31 + Of(v20);
                    h = h * 31 + Of(v21);
                    h = h * 31 + Of(v22);
                    h = h * 31 + Of(v23);
                    h = h * 31 + Of(v24);
                    h = h * 31 + Of(v25);
                    h = h * 31 + Of(v26);
                    h = h * 31 + Of(v27);
                    h = h * 31 + Of(v28);
                    h = h * 31 + Of(v29);
                    h = h * 31 + Of(v30);
                    h = h * 31 + Of(v31);
                    h = h * 31 + Of(v32);
                    h = h * 31 + Of(v33);
                    h = h * 31 + Of(v34);
                    h = h * 31 + Of(v35);
                    h = h * 31 + Of(v36);
                    h = h * 31 + Of(v37);
                    h = h * 31 + Of(v38);
                    h = h * 31 + Of(v39);
                    h = h * 31 + Of(v40);
                    h = h * 31 + Of(v41);
                    h = h * 31 + Of(v42);
                    return (int)h;
                }
            }

            static int F2(uint p0, int p1)
            {
                unchecked
                {
                    Span<byte> q51 = stackalloc byte[16];
                    for (int i = 0; i < 16; i++) q51[i] = (byte)(p1 * i + 113);
                    int v52 = (int)(((sbyte)(M[(p1 & 31)]) * 18));
                    uint v53 = (uint)(p1);
                    int v54 = (int)((-(int)(p1)));
                    uint v55 = (uint)(((int)(223) & (int)(94)));
                    int v56 = (int)(M[((int)v55 + 4) & 31] * 1);
                    int v57 = (int)((v52 - 234));
                    int v58 = (int)(M[((int)v57 + 6) & 31] * 5);
                    uint v59 = (uint)(M[((int)p0 + 7) & 31] * 9);
                    int v60 = (int)(M[((int)p1 + 8) & 31] * 1);
                    int v61 = (int)(v55);
                    int v62 = (int)(M[((int)v61 + 10) & 31] * 5);
                    short v63 = (short)(M[((int)p0 + 11) & 31] * 6);
                    int v64 = (int)((H[2] - v56));
                    uint v65 = (uint)(((byte)(42) * (byte)(75)));
                    byte v66 = (byte)(((int)(v62) >> ((int)(133) & 31)));
                    int v67 = (int)(((int)(((int)(p1) > (int)(H[5]) ? (int)(v53) : (int)(q51[10]))) != (int)(((byte)(v64) * (byte)(H[4]))) ? (int)(M[(v59 & 31)]) : (int)(v64)));
                    int v68 = (int)(M[((int)v59 + 16) & 31] * 8);
                    byte v69 = (byte)(M[((int)v54 + 17) & 31] * 1);
                    byte v70 = (byte)(M[((int)v55 + 18) & 31] * 3);
                    for (int i71 = 0; i71 < 5; i71++)
                    {
                        H[(((uint)(41) != (uint)(((int)(M[(v69 & 31)]) >>> ((int)(v67) & 31))) ? (int)(v61) : (int)(p1))) & 7] = (short)(((int)(((short)(i71) * (short)(v61))) >>> ((int)(((short)(v53) * (short)(v54))) & 31)));
                        v55 = (uint)(W[0]);
                        if ((byte)((v67 + v60)) == (byte)(((int)(v56) << ((int)(p0) & 31))))
                        {
                            if ((byte)(v58) > (byte)(v56))
                            {
                                v65 = (uint)((((int)(v58) & (int)(v56)) + ((byte)(215) * (byte)(i71))));
                            }
                            else
                            {
                                L[(((byte)(198) * (byte)(W[7]))) & 3] = (long)(190);
                            }
                        }
                        else
                        {
                            p0 = (uint)(((int)(((int)(((int)(v62) << ((int)(v64) & 31))) | (int)(((int)((uint)(i71) / ((uint)(v62) | 1u)))))) * (int)(((byte)(v54) * (byte)(((int)(p1) >>> ((int)(v67) & 7)))))));
                        }
                        for (int j72 = 0; j72 < 4; j72++)
                        {
                            for (byte w73 = (byte)(((byte)(p0) / 3)); w73 > 0; w73 >>= 1)
                            {
                                v57 += (int)(w73 % 3);
                            }
                            if ((int)(((byte)(v59) * (byte)(v70))) > (int)((W[4] + 257)))
                            {
                                v58 = (int)(((int)(v56) | (int)((~(int)(v53)))));
                            }
                            else
                            {
                                v70 = (byte)(((sbyte)(((byte)(v70) * (byte)(((int)(q51[8]) * (int)(W[2]))))) * 44));
                            }
                        }
                        v52 += (int)Of(F1((byte)(((byte)(189) * (byte)(v67))), (uint)(((byte)(p1) * (byte)(v67))), (uint)(((int)(v59) * (int)(v57))), (byte)((v56 + v65)), (int)(((short)(v66) * (short)(M[(v68 & 31)])))));
                        if ((uint)((i71 + v53)) <= (uint)(((byte)(27) * (byte)(H[1]))))
                        {
                            for (byte w74 = (byte)(v56); w74 > 0; w74 >>= 1)
                            {
                                v54 += (int)(w74 % 3);
                            }
                        }
                        else
                        {
                            v59 += (uint)Of(F0((int)(((int)(v61) ^ (int)(v58))), (uint)(((short)(M[(v55 & 31)]) * (short)(v59))), (uint)(((int)((uint)(q51[5]) % ((uint)(p1) | 1u))))));
                        }
                    }
                    int h = 7;
                    h = h * 31 + Of(v52);
                    h = h * 31 + Of(v53);
                    h = h * 31 + Of(v54);
                    h = h * 31 + Of(v55);
                    h = h * 31 + Of(v56);
                    h = h * 31 + Of(v57);
                    h = h * 31 + Of(v58);
                    h = h * 31 + Of(v59);
                    h = h * 31 + Of(v60);
                    h = h * 31 + Of(v61);
                    h = h * 31 + Of(v62);
                    h = h * 31 + Of(v63);
                    h = h * 31 + Of(v64);
                    h = h * 31 + Of(v65);
                    h = h * 31 + Of(v66);
                    h = h * 31 + Of(v67);
                    h = h * 31 + Of(v68);
                    h = h * 31 + Of(v69);
                    h = h * 31 + Of(v70);
                    foreach (var x in q51) h = h * 31 + x;
                    return (int)h;
                }
            }

            static void Main()
            {
                int hash = 0;
                for (int k = input; k < input + 4; k++)
                {
                    hash = hash * 31 + Of(F0((int)Seeds[(k * 5 + 5) & 15], (uint)Seeds[(k * 1 + 1) & 15], (uint)Seeds[(k * 4 + 11) & 15]));
                    Console.WriteLine(hash);
                    hash = hash * 31 + Of(F1((byte)Seeds[(k * 6 + 2) & 15], (uint)Seeds[(k * 6 + 4) & 15], (uint)Seeds[(k * 2 + 10) & 15], (byte)Seeds[(k * 4 + 6) & 15], (int)Seeds[(k * 5 + 11) & 15]));
                    Console.WriteLine(hash);
                    hash = hash * 31 + Of(F2((uint)Seeds[(k * 6 + 10) & 15], (int)Seeds[(k * 4 + 13) & 15]));
                    Console.WriteLine(hash);
                }

                foreach (var b in M) hash = hash * 31 + b;
                foreach (var h in H) hash = hash * 31 + h;
                foreach (var w in W) hash = hash * 31 + w;
                foreach (var l in L) hash = hash * 31 + Of(l);
                Console.WriteLine(hash);
            }

        }
        """;
}
