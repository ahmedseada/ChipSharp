// a static with a pattern (KEEP bytes) below the stack, and SIZE bytes on the stack, by MODE. Prints start, the pattern's bytes, a result, the pattern's bytes, end
using System.Runtime.CompilerServices;
using ChipSharp.Hardware;
Console.WriteLine("start");
#if !MAIN
for (var i = 0; i < Kept.Canary.Length; i++) Kept.Canary[i] = 0xA5;
#else
Kept.Canary[7] = 0xA5; // Main asks for its stack before anything runs: the pattern is there from the start
#endif
Console.WriteLine(Kept.Whole());
#if MAIN
Span<byte> big = stackalloc byte[SIZE]; for (var i = 0; i < big.Length; i++) big[i] = (byte)(i * 3); var t = 0; foreach (var b in big) t += b; Console.WriteLine(t);
#elif ISR
Timing.EveryMilliseconds(50); while (Kept.Done == 0) { } Console.WriteLine(Kept.Done);
#else
Console.WriteLine(Work(3));
#endif
Console.WriteLine(Kept.Whole());
Console.WriteLine("end");
#if ISR
[Interrupt(Event.Timer)] static void Tick() { Span<byte> a = stackalloc byte[SIZE]; for (var i = 0; i < a.Length; i++) a[i] = (byte)i; Kept.Done = a[Kept.Canary[3] & 63] + 1; }
#elif METHOD
static int Work(int k) { var a = new byte[SIZE]; for (var i = 0; i < a.Length; i++) a[i] = (byte)(i * k); var s = 0; foreach (var b in a) s += b; return s; }
#elif LOOP
static int Work(int k) { var s = 0; for (var j = 0; j < 3; j++) { var a = new byte[SIZE]; for (var i = 0; i < a.Length; i += k) a[i] = (byte)(i * k + j); foreach (var b in a) s += b; } return s; }
#elif PRINT
static int Work(int k) { var a = new byte[SIZE]; for (var i = 0; i < a.Length; i++) a[i] = (byte)(i * k); var s = 0; foreach (var b in a) s += b; Console.WriteLine(s); Console.WriteLine(a[5]); return s + k; }
#elif DEFAULT
static int Work(int k) { Big b = default; b[k] = 7; var s = b[k + 1] + b[k]; b = default; return s * 10 + b[k]; }
#elif PASS
static int Work(int k) { Big b = default; b[k] = 7; b[SIZE - 1] = 9; return Take(k, b) + b[k]; }
[MethodImpl(MethodImplOptions.NoInlining)] static int Take(int k, Big b) { b[k]++; return b[k] * 100 + b[SIZE - 1]; }
#elif PASSON
static int Work(int k) { Big b = default; b[k] = 7; b[SIZE - 1] = 9; return On(k, b) + b[k]; }
[MethodImpl(MethodImplOptions.NoInlining)] static int On(int k, Big b) => Take(k, b) * 2;
[MethodImpl(MethodImplOptions.NoInlining)] static int Take(int k, Big b) { b[k]++; return b[k] * 100 + b[SIZE - 1]; }
#elif PASSRETURN
static int Work(int k) { Big b = default; b[k] = 7; b[SIZE - 1] = 9; var c = Change(b, k); return c[k] * 100 + b[k] + c[SIZE - 1]; }
[MethodImpl(MethodImplOptions.NoInlining)] static Big Change(Big b, int k) { b[k] = 5; return b; }
#elif RETURN
static int Work(int k) { var b = Give(k); return b[k] * 100 + b[SIZE - 1] + b[k + 1]; }
[MethodImpl(MethodImplOptions.NoInlining)] static Big Give(int k) { Big b = default; b[k] = 7; b[SIZE - 1] = 9; return b; }
#elif COPY
static int Work(int k) { Big a = default, b = default; a[k] = 7; a[SIZE - 1] = 9; Copy(ref b, ref a); a[k] = 1; return b[k] * 100 + b[SIZE - 1] + a[k]; }
[MethodImpl(MethodImplOptions.NoInlining)] static void Copy(ref Big to, ref Big from) { to = from; }
#elif DEEP
static int Work(int k) => Deep(k);
static int Deep(int n) { Span<byte> a = stackalloc byte[SIZE]; a[n & 7] = (byte)n; var below = n == 0 ? 0 : Deep(n - 1); return below * 3 + a[n & 7] + a[(n + 1) & 7]; }
#elif ENDLESS
static int Work(int k) => Deep(k);
static int Deep(int n) { Span<byte> a = stackalloc byte[SIZE]; a[n & 7] = (byte)n; var below = Deep(n + 1); return below * 3 + a[n & 7] + a[(n + 1) & 7]; }
#elif TRY
static int Work(int k) { Big b = default; b[1] = 7; var n = 0; try { n = 1; b[k] = 3; if (Kept.Canary[5] == 1) throw new InvalidOperationException(); n = b[2] + 2; } catch (InvalidOperationException) { n += b[3]; } return n; }
#endif
static class Kept
{
#if MAIN
    public static readonly byte[] Canary = { PATTERN };
#else
    public static readonly byte[] Canary = new byte[KEEP];
#endif
    public static volatile int Done;
    public static int Whole() { var n = 0; foreach (var b in Canary) if (b == 0xA5) n++; return n; }
}
[InlineArray(SIZE)] struct Big { byte e; }
