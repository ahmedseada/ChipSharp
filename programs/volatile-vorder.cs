// Order around volatile accesses, one shape a program (K0 to K11). The handler comes once in each round, a little later each time.
using ChipSharp.Hardware;
#if SWEEP
Timing.EveryMilliseconds(PERIOD); Sweep.Calibrate();
#else
Timing.EveryMilliseconds(1000);
#endif
var wrong = 0; var came = 0;
for (var n = 0; n < ROUNDS; n++) { Box.Reset();
#if SWEEP
 Sweep.Wait(n);
#endif
 Box.Mark = n; var r = Shapes.Run(); Box.Mark = -1; if (Box.Seen != 0 && Box.Late == 0) { came++; if (r != 0) wrong++; } }
Console.WriteLine(wrong); Console.WriteLine(came); Console.WriteLine("end"); if (Box.Seen == 987654) for (var i = 0; i < Box.Seen; i++) Console.WriteLine(Shapes.WriteCall(Box.Data, i) + Shapes.WriteCall(Box.Other, 3) + Shapes.ReadCall(Box.Data, i) + Shapes.ReadCall(Box.Other, 4));
[Interrupt(Event.Timer)] static void Tick() { Box.Ticks++; if (Box.Mark < 0) return; var r = Box.Ready;
 if (r == 1) { Box.Seen = Box.Data[0]; Box.Ready = 0; } else if (r == 2) { Box.Seen = Box.Item[0].A * 100 + Box.Item[0].B; Box.Ready = 0; }
 else if (r == 5) { Box.Data[1] += 7; Box.Seen = 1; Box.Ready = 0; } else if (r == 7) { Box.Data[1] = 9; Box.Seen = 1; Box.Ready = 6; } else if (r == 8) { Box.Item[1].A = 9; Box.Item[1].B = 10; Box.Seen = 1; Box.Ready = 6; }
#if K9
 else if (r == 9) Box.Seen = Box.Data[0];
#endif
#if K10 || K11
 else if (r == 10) { Box.Seen = Box.Node!.Value; Box.Ready = 0; } else if (r == 11) { Box.Node!.Value += 7; Box.Seen = 1; Box.Ready = 0; }
#endif
}
static class Shapes {
 public static int Run() {
#if K0
  Box.Data[0] = 11; Box.Ready = 1; Wait(1); Box.Data[0] = 22; Box.Ready = 3; return Box.Seen - 11;                         // write side, an array
#elif K1
  Box.Item[0].A = 11; Box.Item[0].B = 12; Box.Ready = 2; Wait(2); Box.Item[0].A = 22; Box.Item[0].B = 23; Box.Ready = 3; return Box.Seen - 11 * 100 - 12;   // fields of a struct in an array
#elif K2
  Box.Item[0] = new Pair { A = 11, B = 12 }; Box.Ready = 2; Wait(2); Box.Item[0] = new Pair { A = 22, B = 23 }; Box.Ready = 3; return Box.Seen - 11 * 100 - 12;   // the whole struct
#elif K3
  return WriteCall(Box.Data, 0);                                                                                              // in a callee that is not inlined
#elif K4
  var before = Box.Data[1]; Box.Ready = 5; Wait(5); return Box.Data[1] - before - 7;                                         // read side: read before the wait and after it
#elif K5
  var a = Box.Data[1]; Box.Ready = 7; var g = Box.Data[1]; for (var w = 0; w < LIMIT; w++) { var o = Box.Data[1]; if (Box.Ready == 6) { var c = Box.Data[1]; Box.Ready = 0; return c - 9; } g += o; } return a + g == -1 ? 1 : 0;   // "if (ready) { copy; ready = false; }"
#elif K6
  var a = Box.Item[1]; Box.Ready = 8; for (var w = 0; w < LIMIT; w++) { var o = Box.Item[1]; if (Box.Ready == 6) { var c = Box.Item[1]; Box.Ready = 0; return c.A * 100 + c.B - 910; } a.A += o.A; } return a.A == -1 ? 1 : 0;   // the same with a struct
#elif K7
  return ReadCall(Box.Data, 1);                                                                                               // in a callee that is not inlined
#elif K8
  return ByRef(ref Box.Data[1]);                                                                                              // through a ref
#elif K9
  Box.Data[0] = 11; Box.Ready = 1; Box.Data[0] = 22; Box.Ready = 9; Box.Data[0] = 33; Box.Ready = 3; return Box.Seen is 5 ? 1 : 0; // no wait: never what was there before the 11
#elif K10
  Box.Node!.Value = 11; Box.Ready = 10; Wait(10); Box.Node.Value = 22; Box.Ready = 3; return Box.Seen - 11;                 // write side, an object's field
#else
  var before = Box.Node!.Value; Box.Ready = 11; Wait(11); return Box.Node.Value - before - 7;                               // read side, an object's field
#endif
 }
 static void Wait(int s) { var w = 0; while (Box.Ready == s && ++w < LIMIT) { } if (w >= LIMIT) Box.Late = 1; }   // a handler that comes after the wait was given up may see, or change, what comes next: such a round does not count
 public static int WriteCall(int[] to, int k) { var x = 0; for (var i = 0; i < k; i++) { x = x * 31 + to[i & 1]; if ((x & 7) == k) x ^= i; else x += to[1]; } to[0] = 11; Box.Ready = 1; var w = 0; while (Box.Ready == 1 && ++w < LIMIT) { } if (w >= LIMIT) Box.Late = 1; to[0] = 22; Box.Ready = 3; for (var i = 0; i < k; i++) { x = x * 29 - to[i & 1]; if ((x & 3) == 1) x ^= to[0]; } return Box.Seen - 11 + (x == 12345 ? 1 : 0); }
 public static int ReadCall(int[] from, int k) { var x = 0; var before = from[1]; for (var i = 1; i < k; i++) { x = x * 31 + from[i & 1]; if ((x & 7) == k) x ^= i; else x += from[0]; } Box.Ready = 5; var w = 0; while (Box.Ready == 5 && ++w < LIMIT) { } if (w >= LIMIT) Box.Late = 1; var after = from[1]; for (var i = 1; i < k; i++) { x = x * 29 - from[i & 1]; if ((x & 3) == 1) x ^= from[0]; } return after - before - 7 + (x == 12345 ? 1 : 0); }
 static int ByRef(ref int at) { var a = at; Box.Ready = 7; for (var w = 0; w < LIMIT; w++) { var o = at; if (Box.Ready == 6) { var c = at; Box.Ready = 0; return c - 9; } a += o; } return a == -1 ? 1 : 0; }
}
#if SWEEP
static class Sweep { static int period, low = 1, high = 400000; public static void Calibrate() { }
 // the loops from one tick to the next, found by halving, with the same loop that waits afterwards
 public static void Wait(int n) { while (true) { var t = Box.Ticks; while (Box.Ticks == t) ; t = Box.Ticks; var limit = period == 0 ? low + (high - low) / 2 : period + 20 - n / 4; var i = 0; for (; i < limit && Box.Ticks == t; i++) Box.Dummy = i;
   if (period != 0) break; if (i < limit) high = limit; else low = limit; if (high - low < 2) period = low; } for (var i = n % 4; i > 0; i--) Box.Dummy = i; } }
#endif
static class Box { public static readonly int[] Data = new int[2], Other = new int[2]; public static readonly Pair[] Item = new Pair[2]; public static volatile int Ready, Seen, Mark, Dummy, Ticks, Limit, Late;
#if K10 || K11
 public static Node? Node = new Node();
#endif
 public static void Reset() { Mark = -1; Ready = 0; Seen = 0; Late = 0; Data[0] = 5; Data[1] = 1; Item[0] = new Pair { A = 5, B = 5 }; Item[1] = new Pair { A = 1, B = 1 };
#if K10 || K11
 Node!.Value = 5;
#endif
 Ready = 4; } }
struct Pair { public int A, B; }
#if K10 || K11
class Node { public int Value; }
#endif
