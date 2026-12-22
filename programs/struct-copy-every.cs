// The snapshot against a handler that writes the original at every point: for each shape the handler comes once in each round, a little later each time (the harness, or the round's delay, moves it).
using System.Runtime.CompilerServices; using ChipSharp.Hardware;
#if SWEEP
Timing.EveryMilliseconds(1); Sweep.Calibrate();
#else
Timing.EveryMilliseconds(1000);
#endif
for (var s = 0; s < SHAPES; s++) { var wrong = 0; Box.Shape = s; for (var n = 0; n < ROUNDS; n++) { Box.Set((byte)(n * 7 + s)); Box.IsrWrong = 0;
#if SWEEP
 Sweep.Wait(n);
#endif
 Box.Mark = n; if (Shapes.Run(s, Box.First) != 0) wrong++; Box.Mark = -1; wrong += Box.IsrWrong; } Console.WriteLine(wrong); Console.WriteLine(Box.Hits); }
Console.WriteLine("end"); Box.Shape = -1; if (Box.Ticks == 987654321) { for (var i = 1; i < Box.Ticks; i++) Console.WriteLine(Shapes.More(Box.Last, (byte)i, i)); }
[Interrupt(Event.Timer)] static void Tick() { Box.Ticks++; var s = Box.Shape; if (s < 0 || Box.Mark < 0) return;
 if (s == 11) { if (!Box.Busy) { Box.Hits++; var f = Box.Items[1].Data[0]; for (var i = 1; i < Packet.Size; i++) if (Box.Items[1].Data[i] != (byte)(f + i)) { Box.IsrWrong++; return; } } return; }
 if (s == 4 || (s == 1 || s == 3 ? Box.Plain[0] : Box.Empty)) { Box.Hits++; for (var i = 0; i < Packet.Size; i++) Box.Items[0].Data[i] = (byte)(200 - i * 5); } }
static class Shapes {
 public static int Run(int s, byte f) { switch (s) {
  case 0: { var p = Box.Items[0]; Box.Empty = true; return Check(p, f, 1); }                      // a volatile flag after the copy
  case 1: { var p = Box.Items[0]; Box.Plain[0] = true; return Check(p, f, 1); }                 // a plain field after it
  case 2: return GiveThenCheck(Box.Items[0], f, 1);                                               // the volatile write in the callee, before it reads
  case 3: return PlainThenCheck(Box.Items[0], f, 1);                                              // a plain write there
  case 4: { var p = Box.Items[0]; var a = Hash(p, 1); Box.Dummy = 1; var b = Hash(p, 1); return a - b; } // no flag: torn is C#'s own, but it must stay what it was
  case 5: { var p = Take(); Box.Empty = true; return Check(p, f, 1); }                            // returned straight from the array
  case 6: { var p = TakeAndGive(); return Check(p, f, 1); }                                       // returned after the flag
  case 7: { Box.Last = Box.Items[0]; Box.Empty = true; return Check(Box.Last, f, 1); }            // straight from one static to another
  case 8: return ByRef(ref Box.Items[0], f);                                                      // read through a ref
  case 9: { var p = Box.Items[0]; Box.Empty = true; return Many(p, f, 1, 2, 3, 4, 5, 6, 7, 8); }  // more arguments than an AVR's registers hold
  case 10: return Outer(Box.Items[0], f);                                                         // through two calls
  default: { var p = Make(f); Box.Busy = true; Box.Items[1] = p; Box.Busy = false; var q = Make((byte)(f + 9)); Box.Busy = true; Box.Items[1] = q; Box.Busy = false; return 0; } // written to memory the handler reads
 } }
 static int Check(Packet p, byte f, int step) { var bad = 0; var a = 1; var b = 2; for (var i = 0; i < Packet.Size; i++) { if (p.Data[i] != (byte)(f + i)) bad++; a = a * 31 + p.Data[i] * step; b ^= a >> 3; if ((a & 7) == step) b += a; else if ((b & 3) == 1) a -= b; } for (var i = Packet.Size - 1; i >= 0; i -= step) { if (p.Data[i] != (byte)(f + i)) bad++; a += p.Data[i] * b; b = b * 5 + a; if (b == 12345) a++; } return (a ^ b) == 123456789 ? 1000 : bad; }
 static int GiveThenCheck(Packet p, byte f, int step) { Box.Empty = true; var bad = 0; var a = 1; var b = 2; for (var i = 0; i < Packet.Size; i++) { if (p.Data[i] != (byte)(f + i)) bad++; a = a * 29 + p.Data[i] * step; b ^= a >> 3; if ((a & 7) == step) b += a; else if ((b & 3) == 1) a -= b; } for (var i = Packet.Size - 1; i >= 0; i -= step) { if (p.Data[i] != (byte)(f + i)) bad++; a += p.Data[i] * b; b = b * 7 + a; if (b == 12345) a++; } return (a ^ b) == 123456789 ? 1000 : bad; }
 static int PlainThenCheck(Packet p, byte f, int step) { Box.Plain[0] = true; var bad = 0; var a = 1; var b = 2; for (var i = 0; i < Packet.Size; i++) { if (p.Data[i] != (byte)(f + i)) bad++; a = a * 27 + p.Data[i] * step; b ^= a >> 3; if ((a & 7) == step) b += a; else if ((b & 3) == 1) a -= b; } for (var i = Packet.Size - 1; i >= 0; i -= step) { if (p.Data[i] != (byte)(f + i)) bad++; a += p.Data[i] * b; b = b * 9 + a; if (b == 12345) a++; } return (a ^ b) == 123456789 ? 1000 : bad; }
 static int Many(Packet p, byte f, long a1, long a2, long a3, long a4, long a5, long a6, long a7, long a8) { var bad = 0; long a = a1; var b = a2; for (var i = 0; i < Packet.Size; i++) { if (p.Data[i] != (byte)(f + i)) bad++; a = a * a3 + p.Data[i] * a4; b ^= a >> 3; if ((a & 7) == a5) b += a; else if ((b & 3) == a6) a -= b; } for (var i = Packet.Size - 1; i >= 0; i--) { if (p.Data[i] != (byte)(f + i)) bad++; a += p.Data[i] * b; b = b * a7 + a; if (b == a8) a++; } return (a ^ b) == 123456789 ? 1000 : bad; }
 static int Hash(Packet p, int step) { var a = 1; var b = 2; for (var i = 0; i < Packet.Size; i++) { a = a * 31 + p.Data[i] * step; b ^= a >> 3; if ((a & 7) == step) b += a; else if ((b & 3) == 1) a -= b; } for (var i = Packet.Size - 1; i >= 0; i -= step) { a += p.Data[i] * b; b = b * 5 + a; if (b == 12345) a++; } return a + b; }
 public static int More(Packet p, byte f, int s) => Check(p, f, s) + Check(Box.Last, 3, s + 1) + GiveThenCheck(p, f, s) + GiveThenCheck(Box.Last, 3, s + 1) + PlainThenCheck(p, f, s) + PlainThenCheck(Box.Last, 3, s + 1) + Many(p, f, s, 2, 3, 4, 5, 6, 7, 8) + Many(Box.Last, f, 1, s, 3, 4, 5, 6, 7, 8);
 static Packet Take() => Box.Items[0];
 static Packet TakeAndGive() { var p = Box.Items[0]; Box.Empty = true; return p; }
 static int ByRef(ref Packet from, byte f) { var p = from; Box.Empty = true; return Check(p, f, 1); }
 static int Outer(Packet p, byte f) { Box.Empty = true; return Check(p, f, 1); }
 static Packet Make(byte f) { Packet p = default; for (var i = 0; i < Packet.Size; i++) p.Data[i] = (byte)(f + i); return p; }
}
#if SWEEP
static class Sweep { static int period; public static void Calibrate() { Loop(1); var t = Box.Ticks; while (Box.Ticks == t) ; Box.Limit = 1000000; period = Loop(Box.Limit); Box.Limit = 1000000; while (Box.Ticks == t + 1) ; period = Math.Min(period, Loop(Box.Limit)); Console.WriteLine(period); }
 static int Loop(int n) { var t = Box.Ticks; var i = 0; for (; i < n && Box.Ticks == t; i++) Box.Dummy = i; return i; }
 public static void Wait(int n) { var t = Box.Ticks; while (Box.Ticks == t) ; Box.Limit = period - WINDOW + n * STEP; Loop(Box.Limit); } }
#endif
static class Box { public static readonly Packet[] Items = new Packet[2]; public static Packet Last; public static volatile bool Empty, Busy; public static readonly bool[] Plain = new bool[1]; public static volatile int Mark, Shape, Dummy, IsrWrong, Ticks, Hits, Limit; public static int Sink; public static byte First;
 public static void Set(byte f) { Mark = -1; Empty = false; Plain[0] = false; First = f; for (var i = 0; i < Packet.Size; i++) { Items[0].Data[i] = (byte)(f + i); Items[1].Data[i] = (byte)(f + i); } } }
struct Packet { public const int Size = SIZE; public Data Data; } [InlineArray(Packet.Size)] struct Data { byte e; }
