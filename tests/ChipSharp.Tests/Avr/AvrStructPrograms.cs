using System.Globalization;
using ChipSharp.Ir;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The programs of the AVR struct fix (dc5afaa4, merged as da4c4495: a struct of 32 bytes or more is bytes in memory on an
/// AVR, and a call with more than 63 bytes of arguments on the stack passes them in one struct by its address) and of the
/// Structs/Large fix (1f0e8d2a, merged as 56f21cae: a function that copies big structs is one function again and checks the
/// stack in its own frame), as their pieces ran them against .NET. Some are written without <c>using System;</c>, as they
/// were: they compile with <see cref="Usings"/>.
/// </summary>
internal static class AvrStructPrograms
{
    /// <summary>The usings the programs here take for granted, as a project's implicit usings give them.</summary>
    public const string Usings = "global using System;\nglobal using System.Collections.Generic;\n";

    /// <summary>
    /// A struct of <paramref name="size"/> bytes made, passed, changed by the callee and returned (red6 at 96 bytes:
    /// -2034634218 for .NET's 707343215 before the fix; 72 bytes on the ATtiny85). With <paramref name="waitForUsb"/> it
    /// waits 400 ms first, as the Pro Micro's USB console prints nothing before the PC opens its port.
    /// </summary>
    public static string Reduced(int size, bool waitForUsb = false) => $$"""
        using System.Runtime.CompilerServices;
        {{(waitForUsb ? "ChipSharp.Hardware.Timing.DelayMilliseconds(400); " : "")}}var b = Make(7, 11, 13, 17); Console.WriteLine(Sum(b)); Console.WriteLine(Sum(Change(b, 5)));
        static Big Make(int k, int m, int n, int o) { Big r = default; for (var i = 0; i < {{size}}; i++) r[i] = (byte)(i * k + (i ^ m) - n * (i & 3) + (i % 7) * o + (r[(i * 5) & 63] ^ k)); return r; }
        static Big Change(Big x, int k) { for (var i = 0; i < {{size}}; i += k) x[i] ^= 0x55; return x; }
        static int Sum(Big x) { var s = 0; for (var i = 0; i < {{size}}; i++) s = s * 3 + x[i]; return s; }
        [InlineArray({{size}})] struct Big { byte e; }
        """;

    /// <summary><see cref="ArgumentsTemplate"/> with structs of <paramref name="size"/> bytes.</summary>
    public static string Arguments(int size) =>
        ArgumentsTemplate.Replace("SIZE", size.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    /// <summary>
    /// Part <paramref name="part"/> (1 to 8) of <see cref="SnapshotsTemplate"/>, or all eight for 0, with structs of
    /// <paramref name="size"/> bytes and a table in flash of <paramref name="size"/> + 8 bytes to read them from.
    /// </summary>
    public static string Snapshots(int size, int part)
    {
        var table = string.Join(", ", Enumerable.Range(0, size + 8).Select(i => ((i * 7) + 1) & 255));
        return $"#define {(part == 0 ? "ALL" : "P" + part.ToString(CultureInfo.InvariantCulture))}\n" + SnapshotsTemplate
            .Replace("SIZE", size.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("[TABLE]", "[" + table + "]", StringComparison.Ordinal);
    }

    /// <summary>
    /// A struct of 420 bytes (52 longs and an int) made zero, passed and returned, kept in a static field: its copies were
    /// 54 KB of code before the zero of such a struct became llvm.memset (1f0e8d2a).
    /// </summary>
    public const string PassedAndReturned420 = """
        using System;

        struct Big
        {
            public long A0, A1, A2, A3, A4, A5, A6, A7, A8, A9, B0, B1, B2, B3, B4, B5, B6, B7, B8, B9;
            public long C0, C1, C2, C3, C4, C5, C6, C7, C8, C9, D0, D1, D2, D3, D4, D5, D6, D7, D8, D9;
            public long E0, E1, E2, E3, E4, E5, E6, E7, E8, E9, F0, F1;
            public int Tag;

            public readonly long Sum => A0 + A9 + B5 + C0 + D9 + E4 + F1 + Tag;
        }

        class Program
        {
            static Big saved;

            static Big Twice(Big b, int k)
            {
                for (int i = 0; i < k; i++)
                {
                    b.A0 += b.A0 + i;
                    b.F1 ^= b.Tag;
                    b.Tag += 3;
                }

                return b;
            }

            static void Main()
            {
                Big b = default;
                b.A0 = 5;
                b.F1 = 77;
                b.Tag = 9;
                saved = Twice(b, 3);
                Console.WriteLine(saved.Sum);
                var c = Twice(saved, 4);
                Console.WriteLine(c.Sum - saved.Sum);
                saved = default;
                Console.WriteLine(Twice(saved, 2).Sum);
            }
        }
        """;

    /// <summary>
    /// A static field of <paramref name="keep"/> bytes, the first of the program's variables (at the bottom of the RAM,
    /// below the stack), and two structs of <paramref name="size"/> bytes by value: in Main when <paramref name="inMain"/>,
    /// else in a method that calls itself (so that it stays a function of its own: ChipSharp inlines what it likes, and
    /// [MethodImpl(NoInlining)] is not among what it reads), which Main calls once the field is filled and "start" printed.
    /// It ends with the number of the field's bytes that changed.
    /// </summary>
    public static string Overflow(int size, int keep, bool inMain) => $$"""
        using System;
        using System.Runtime.CompilerServices;

        for (var i = 0; i < {{keep}}; i++) P.Keep[i] = (byte)(i ^ 90);
        Console.WriteLine("start");
        {{(inMain
            ? $"Big b = default; for (var i = 0; i < {size}; i++) b[i] = (byte)(i * 7); var c = b; c[3] = 1; Console.WriteLine(P.Sum(ref b) + P.Sum(ref c));"
            : "Console.WriteLine(P.Work(5, P.Depth));")}}
        Console.WriteLine(P.Bad());

        static class P
        {
            public static Keeps Keep;
            public static int Depth = 1;

            public static int Bad() { var n = 0; for (var i = 0; i < {{keep}}; i++) if (Keep[i] != (byte)(i ^ 90)) n++; return n; }

            public static int Work(int k, int n)
            {
                var b = Make(k);
                var c = Turn(b, n + 3);
                return n == 0 ? Sum(ref b) + Sum(ref c) : Work(k, n - 1) + Sum(ref c) - Sum(ref b);
            }

            static Big Make(int k) { Big r = default; for (var i = 0; i < {{size}}; i++) r[i] = (byte)(i * k); return r; }

            static Big Turn(Big x, int k) { for (var i = 0; i < {{size}}; i++) x[i] ^= (byte)(k * i); return x; }

            public static int Sum(ref Big x) { var s = 0; for (var i = 0; i < {{size}}; i++) s = s * 31 + x[i]; return s; }
        }

        [InlineArray({{keep}})] struct Keeps { byte e; }
        [InlineArray({{size}})] struct Big { byte e; }
        """;

    /// <summary>
    /// A TIR module whose Main calls functions it picks as it runs, through their addresses (as a delegate, a virtual or an
    /// interface method would): two that take two structs of <paramref name="size"/> bytes, an int and a byte; two that take
    /// and return such a struct; two that take 45 numbers, more than 63 bytes on the stack. The calls know only the types, so
    /// they must pass the arguments as the functions take them. Also what it must print, worked out here
    /// (avr-struct-calls-through-addresses.cs of the struct fix).
    /// </summary>
    public static (TirModule Module, IReadOnlyList<int> Expected) CallsThroughAddresses(int size)
    {
        var module = new TirModule("Indirect");
        var i32 = TirType.I32;
        var big = new TirStructType("Big", ("e", new TirArrayType(TirType.I8, size)));
        var write = module.AddExternalFunction("ChipSharp.Runtime.WriteLineInt32", TirType.Void, ("value", i32));
        var pick = module.AddGlobal("pick", i32);
        var one = module.AddGlobal("one", big);
        var two = module.AddGlobal("two", big);

        // Sum(p): s = s * 3 + p[i] over the struct's bytes; Fill(p, k): p[i] = i * k
        var sum = Loop("Sum", i32, (b, f, i) =>
        {
            var s = f.Slots[1];
            var value = b.Convert(b.Load(TirType.I8, b.ElementAddress(f.Parameters[0], TirType.I8, b.Load(i))), i32, unsigned: true);
            b.Store(s, b.Binary(TirBinaryOp.Add, b.Binary(TirBinaryOp.Mul, b.Load(s), b.Const(i32, 3)), value));
        }, (b, f) => b.Return(b.Load(f.Slots[1])), ("p", TirType.Ptr));
        var fill = Loop("Fill", TirType.Void, (b, f, i) => b.Store(b.ElementAddress(f.Parameters[0], TirType.I8, b.Load(i)),
            b.Convert(b.Binary(TirBinaryOp.Mul, b.Load(i), f.Parameters[1]), TirType.I8)), (b, _) => b.Return(),
            ("p", TirType.Ptr), ("k", i32));

        // Take(x, a, y, c) = (Sum(x) - Sum(y)) * k + a + c
        TirFunction Take(string name, int k)
        {
            var f = module.AddFunction(name, i32, ("x", big), ("a", i32), ("y", big), ("c", TirType.I8));
            var (x, y) = (f.AddSlot("sx", big), f.AddSlot("sy", big));
            var b = new TirBuilder(f.AddBlock("entry"));
            b.Store(x, f.Parameters[0]);
            b.Store(y, f.Parameters[2]);
            var difference = b.Binary(TirBinaryOp.Sub, b.Call(sum, b.AddressOf(x)), b.Call(sum, b.AddressOf(y)));
            b.Return(b.Binary(TirBinaryOp.Add, b.Binary(TirBinaryOp.Mul, difference, b.Const(i32, k)),
                b.Binary(TirBinaryOp.Add, f.Parameters[1], b.Convert(f.Parameters[3], i32, unsigned: true))));
            return f;
        }

        // Give(x, k): x with its byte k set to the low byte of k's argument
        TirFunction Give(string name, int k)
        {
            var f = module.AddFunction(name, big, ("x", big), ("k", i32));
            var s = f.AddSlot("s", big);
            var b = new TirBuilder(f.AddBlock("entry"));
            b.Store(s, f.Parameters[0]);
            b.Store(b.ElementAddress(b.FieldAddress(b.AddressOf(s), big, 0), TirType.I8, b.Const(i32, k)),
                b.Convert(f.Parameters[1], TirType.I8));
            b.Return(b.Load(s));
            return f;
        }

        // Many(p0..p44): s = s * k + p over 45 parameters, every third an int, the others bytes
        TirFunction Many(string name, int k)
        {
            var f = module.AddFunction(name, i32,
                [.. Enumerable.Range(0, 45).Select(i => ("p" + i.ToString(CultureInfo.InvariantCulture), i % 3 == 0 ? i32 : TirType.I8))]);
            var b = new TirBuilder(f.AddBlock("entry"));
            TirValue s = b.Const(i32, k);
            foreach (var parameter in f.Parameters)
            {
                s = b.Binary(TirBinaryOp.Add, b.Binary(TirBinaryOp.Mul, s, b.Const(i32, k)),
                    parameter.Type == i32 ? parameter : b.Convert(parameter, i32, unsigned: true));
            }

            b.Return(s);
            return f;
        }

        var (take1, take2, give1, give2, many1, many2) = (Take("TakeOne", 3), Take("TakeTwo", 5), Give("GiveOne", 1),
            Give("GiveTwo", 2), Many("ManyOne", 3), Many("ManyTwo", 7));
        var main = module.AddFunction("Main", TirType.Void);
        var r = main.AddSlot("r", big);
        var ir = new TirBuilder(main.AddBlock("entry"));
        ir.Call(fill, ir.AddressOf(one), ir.Const(i32, 7));
        ir.Call(fill, ir.AddressOf(two), ir.Const(i32, 13));

        // the first function's address, or the second's when pick (volatile) is 1
        TirValue Pick(TirFunction first, TirFunction second)
        {
            var which = ir.Convert(ir.Load(i32, ir.AddressOf(pick), isVolatile: true), TirType.NativeInt);
            var (a, b) = (ir.PtrToInt(ir.AddressOf(first), TirType.NativeInt), ir.PtrToInt(ir.AddressOf(second), TirType.NativeInt));
            return ir.IntToPtr(ir.Binary(TirBinaryOp.Add, ir.Binary(TirBinaryOp.Mul, which, ir.Binary(TirBinaryOp.Sub, b, a)), a));
        }

        for (var round = 0; round < 2; round++)
        {
            ir.Store(ir.AddressOf(pick), ir.Const(i32, round), isVolatile: true);
            ir.Call(write, ir.CallIndirect(i32, Pick(take1, take2), ir.Load(big, ir.AddressOf(one)), ir.Const(i32, 1000),
                ir.Load(big, ir.AddressOf(two)), ir.Const(TirType.I8, 77)));
            ir.Store(r, ir.CallIndirect(big, Pick(give1, give2), ir.Load(big, ir.AddressOf(one)), ir.Const(i32, 200)));
            ir.Call(write, ir.Call(sum, ir.AddressOf(r)));
            ir.Store(ir.AddressOf(two), ir.Load(r));
            ir.Call(write, ir.Call(sum, ir.AddressOf(two)));
            ir.Call(write, ir.CallIndirect(i32, Pick(many1, many2), [.. Enumerable.Range(0, 45).Select(i =>
                (TirValue)(i % 3 == 0 ? ir.Const(i32, (i * 100003) - 5) : ir.Const(TirType.I8, i * 5 % 120)))]));
        }

        ir.Return();
        module.EntryPoint = main;

        // what it prints: the same in C#
        byte[] Filled(int k) => [.. Enumerable.Range(0, size).Select(i => (byte)(i * k))];
        static int Sum(byte[] bytes) => bytes.Aggregate(0, (s, b) => (s * 3) + b);
        static int Numbers(int k) => Enumerable.Range(0, 45).Aggregate(k, (s, i) => (s * k) + (i % 3 == 0 ? (i * 100003) - 5 : i * 5 % 120));
        var (first, second) = (Filled(7), Filled(13));
        var expected = new List<int>();
        for (var round = 0; round < 2; round++)
        {
            expected.Add(((Sum(first) - Sum(second)) * (round == 0 ? 3 : 5)) + 1077);
            var given = (byte[])first.Clone();
            given[round + 1] = 200;
            expected.Add(Sum(given));
            second = given;
            expected.Add(Sum(second));
            expected.Add(Numbers(round == 0 ? 3 : 7));
        }

        return (module, expected);

        // a function of the module with slots i and s and a loop over i from 0 to size
        TirFunction Loop(string name, TirType result, Action<TirBuilder, TirFunction, TirSlot> body,
            Action<TirBuilder, TirFunction> done, params (string, TirType)[] parameters)
        {
            var f = module.AddFunction(name, result, parameters);
            var i = f.AddSlot("i", i32);
            f.AddSlot("s", i32);
            var (entry, test, loop, end) = (f.AddBlock("entry"), f.AddBlock("test"), f.AddBlock("loop"), f.AddBlock("end"));
            var b = new TirBuilder(entry);
            b.Jump(test);
            b.Block = test;
            b.Branch(b.Compare(TirCompareOp.Lt, b.Load(i), b.Const(i32, size)), loop, end);
            b.Block = loop;
            body(b, f, i);
            b.Store(i, b.Binary(TirBinaryOp.Add, b.Load(i), b.Const(i32, 1)));
            b.Jump(test);
            b.Block = end;
            done(b, f);
            return f;
        }
    }

    /// <summary>
    /// Calls with more than 63 bytes of arguments: numbers alone (13 longs, 12 doubles, 45 bytes), spans and small structs,
    /// structs of SIZE bytes by value, taken, changed and returned, a recursion that passes one on, a generic struct that
    /// holds one and an interface method that takes one (the struct fix's args.cs).
    /// </summary>
    private const string ArgumentsTemplate = """
        // calls with more than 63 bytes of arguments: numbers alone, small structs and spans, a delegate, an interface, a virtual method, a function pointer, structs, and what must stay a copy
        using System.Runtime.CompilerServices;
        var u = new Unit { K = 3 };
        Console.WriteLine(Longs(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, true, 250));
        Console.WriteLine(Doubles(1.5, 2.25, 3.125, 4.5, 5.5, 6.75, 7.5, 8.25, 9.5, 10.5, (byte)200, 7.25f) == 1.5 * 1 + 2.25 * 2 + 3.125 * 3 + 4.5 * 4 + 5.5 * 5 + 6.75 * 6 + 7.5 * 7 + 8.25 * 8 + 9.5 * 9 + 10.5 * 10 + 200 + 7.25f);
        Console.WriteLine(Bytes(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45));
        Span<byte> s1 = stackalloc byte[4] { 1, 2, 3, 4 }, s2 = stackalloc byte[4] { 5, 6, 7, 8 };
        var p = new P3 { A = 9, B = 300, C = 7 };
        Console.WriteLine(Spans(s1, s2, s1, s2, p, p, s2, s1, s2, s1, s2, p, (byte)99));
        Big a = default, b = default; Set(ref a, 3); Set(ref b, 5); Console.WriteLine(TwoBig(a, b, 77)); Console.WriteLine(TwoBig2(a, b, 78)); Console.WriteLine(TwoBig(b, a, 79));
          Console.WriteLine(Changes(a, 9)); Console.WriteLine(Sum(ref a)); a = Same(a, b, 1); Console.WriteLine(Sum(ref a)); a = Same(b, a, 0); Console.WriteLine(Sum(ref a)); Console.WriteLine(Deep(a, 3)); Console.WriteLine(Sum(ref a)); Console.WriteLine(Zeros(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, false, 0)); Console.WriteLine(Gen(a, (byte)4, 1) + Gen(b, (byte)200, 2));
        Console.WriteLine(CallI(ref u));
        static int CallI<T>(ref T x) where T : struct, IUnit { Big a = default; Set(ref a, 11); return x.Take(1, a, 2, 200) + x.Take(5, a, 6, 100); }
        [MethodImpl(MethodImplOptions.NoInlining)] static long Longs(long a, long b, long c, long d, long e, long f, long g, long h, long i, long j, long k, bool l, byte m) => a + b * 2 + c * 3 + d * 5 + e * 7 + f * 11 + g * 13 + h * 17 + i * 19 + j * 23 + k * 29 + (l ? 1000 : 0) + m * 31;
        static double Doubles(double a, double b, double c, double d, double e, double f, double g, double h, double i, double j, byte k, float l) => a + b * 2 + c * 3 + d * 4 + e * 5 + f * 6 + g * 7 + h * 8 + i * 9 + j * 10 + k + l;
        static int Bytes(byte a1, byte a2, byte a3, byte a4, byte a5, byte a6, byte a7, byte a8, byte a9, byte b0, byte b1, byte b2, byte b3, byte b4, byte b5, byte b6, byte b7, byte b8, byte b9, byte c0, byte c1, byte c2, byte c3, byte c4, byte c5, byte c6, byte c7, byte c8, byte c9, byte d0, byte d1, byte d2, byte d3, byte d4, byte d5, byte d6, byte d7, byte d8, byte d9, byte e0, byte e1, byte e2, byte e3, byte e4, byte e5) { var s = 0; ReadOnlySpan<byte> all = [a1, a2, a3, a4, a5, a6, a7, a8, a9, b0, b1, b2, b3, b4, b5, b6, b7, b8, b9, c0, c1, c2, c3, c4, c5, c6, c7, c8, c9, d0, d1, d2, d3, d4, d5, d6, d7, d8, d9, e0, e1, e2, e3, e4, e5]; foreach (var x in all) s = s * 3 + x; return s; }
        static int Spans(Span<byte> a, Span<byte> b, Span<byte> c, Span<byte> d, P3 p, P3 q, Span<byte> e, Span<byte> f, Span<byte> g, Span<byte> h, Span<byte> i, P3 r, byte z) => a[0] + b[1] * 3 + c[2] * 5 + d[3] * 7 + p.A * 11 + p.B * 13 + p.C * 17 + q.B * 19 + e[0] * 23 + f[1] * 29 + g[2] * 31 + h[3] * 37 + i[0] * 41 + r.C * 43 + r.B * 47 + z * 53 + a.Length + i.Length;
        static int TwoBig(Big x, Big y, byte k) { var s = (int)k; for (var i = 0; i < N.Size; i++) s = s * 3 + x[i] - y[i] * 2; return s; }
        static int TwoBig2(Big x, Big y, byte k) { var s = (int)k; for (var i = 0; i < N.Size; i++) s = s * 5 + y[i] - x[i] * 2; return s; }
        static int Changes(Big x, int k) { for (var i = 0; i < N.Size; i += 3) x[i] ^= (byte)k; return Sum(ref x); }
        static Big Same(Big x, Big y, int which) { if (which == 0) { x[1] = 99; return x; } y[2] = 98; return y; }
        static int Deep(Big x, int n) { x[n] = (byte)(n * 40); return n == 0 ? Sum(ref x) : Deep(x, n - 1) + x[n] * 3 + Sum(ref x); }
        static int Zeros(long a, long b, long c, long d, long e, long f, long g, long h, byte i, byte j, byte k, byte l, bool m, short n) => (int)(a + b + c + d + e + f + g + h) + i + j + k + l + (m ? 5 : 6) + n;
        static int Gen<T>(T x, byte k, int j) where T : struct { Pair<T> p = default; p.Second = k; p.First = x; return Read(p, j) + k; }
        static int Read<T>(Pair<T> p, int j) where T : struct => p.Second * j;
        static void Set(ref Big r, int k) { for (var i = 0; i < N.Size; i++) r[i] = (byte)(i * k + 3); }
        static int Sum(ref Big x) { var s = 0; for (var i = 0; i < N.Size; i++) s = s * 3 + x[i]; return s; }
        static class N { public const int Size = SIZE; }
        interface IUnit { int Take(int a, Big b, int c, byte d); }
        struct Unit : IUnit { public int K; public int Take(int a, Big b, int c, byte d) { var s = a + c * 3 + d * 5 + K; for (var i = 0; i < N.Size; i++) { s = s * 3 + b[i]; b[i] = 0; } return s; } }
        struct Pair<T> where T : struct { public T First; public byte Second; }
        struct P3 { public byte A; public short B; public byte C; }
        [InlineArray(SIZE)] struct Big { byte e; }
        """;

    /// <summary>
    /// Copies that must be snapshots (the struct fix's trap.cs), in eight parts: P1 assignments and swaps, P2 an argument
    /// that its own callee changes through a ref, P3 results assigned to their own argument, P4 copies through refs onto
    /// themselves, P5 copies between overlapping bytes of a span, P6 the fields of a struct of three, P7 a static field and
    /// a table in flash, P8 copies in a loop and conditional ones. TRY needs a heap and is left out.
    /// </summary>
    private const string SnapshotsTemplate = """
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
        """;

    /// <summary>
    /// The struct fix's reviewer's own program: a struct of 80 bytes (a short, 70 bytes, a long) passed, changed by the callee,
    /// returned, passed on in a recursion, and a call of 12 longs. Four of its seven lines were wrong before the fix.
    /// </summary>
    public const string ReviewerCheck = """
        using System.Runtime.CompilerServices;
        var a = new Rec { Id = 7, Total = 123456789012L };
        for (var i = 0; i < 70; i++) a.Data[i] = (byte)(i * 37 + 5);
        var before = Hash(a, 1);
        var c = Bump(a, 3, 1000000007L, 9);
        Console.WriteLine(before); Console.WriteLine(Hash(a, 1) == before ? "kept" : "CHANGED");
        Console.WriteLine(Hash(c, 2)); Console.WriteLine(c.Total); Console.WriteLine(c.Id);
        Console.WriteLine(Deep(c, 4));
        Console.WriteLine(Many(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12));
        [MethodImpl(MethodImplOptions.NoInlining)] static int Hash(Rec r, int k) { var h = r.Id + k; for (var i = 0; i < 70; i++) h = h * 31 + r.Data[i]; return h ^ (int)r.Total; }
        [MethodImpl(MethodImplOptions.NoInlining)] static Rec Bump(Rec r, int step, long add, byte v) { for (var i = 0; i < 70; i += step) r.Data[i] += v; r.Total += add; r.Id = (short)-r.Id; return r; }
        [MethodImpl(MethodImplOptions.NoInlining)] static int Deep(Rec r, int n) { if (n == 0) return Hash(r, 0); r.Data[n] ^= 0xFF; return Deep(r, n - 1) + r.Data[n + 1]; }
        [MethodImpl(MethodImplOptions.NoInlining)] static long Many(long a, long b, long c, long d, long e, long f, long g, long h, long i, long j, long k, long l) => a + 2 * b + 3 * c + 5 * d + 7 * e + 11 * f + 13 * g + 17 * h + 19 * i + 23 * j + 29 * k + 31 * l;
        struct Rec { public short Id; public Buf Data; public long Total; }
        [InlineArray(70)] struct Buf { byte e; }
        """;
}
