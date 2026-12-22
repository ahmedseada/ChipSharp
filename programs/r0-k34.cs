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
