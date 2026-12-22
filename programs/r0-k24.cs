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
