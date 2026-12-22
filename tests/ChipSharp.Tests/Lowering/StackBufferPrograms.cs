using ChipSharp.Build;
using ChipSharp.Tests.Library;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Lowering;

/// <summary>
/// The programs of the stack-buffers wave's tests (2026-12-22: collection expressions into Span and ReadOnlySpan, params
/// spans, [InlineArray] structs and ChipSharp.Hardware's Bytes8 to Text32, all kept on the stack without stackalloc), each
/// with what .NET prints for it: the wave's probes p1 to p16 made test programs. A value the compiler cannot fold comes
/// from a static field (count = 77), so the elements are not all constants.
/// </summary>
internal static class StackBufferPrograms
{
    /// <summary>
    /// Collection expressions into spans of bytes, ints and chars (one from a constant table, read-only data), params
    /// spans of bytes and ints with no, one and three arguments, a struct of the program's own marked [InlineArray]
    /// indexed by a constant and by a value of the run, viewed as a span, enumerated and sliced; [] (probe p1).
    /// </summary>
    public const string Spans = """
        using System;
        using System.Runtime.CompilerServices;

        static class Program
        {
            [InlineArray(8)]
            struct Buf8 { private byte _e0; }

            static int Sum(ReadOnlySpan<byte> s)
            {
                int t = 0;
                foreach (var b in s) t += b;
                return t;
            }

            static int SumP(params ReadOnlySpan<byte> s) => Sum(s);
            static int SumI(params ReadOnlySpan<int> s) { int t = 0; foreach (var v in s) t += v; return t; }

            static byte Seed = 77;

            static void Main()
            {
                byte count = Seed;
                Span<byte> a = [1, 2, count];
                Console.WriteLine(Sum(a));
                ReadOnlySpan<byte> b = [1, 2, 3];
                Console.WriteLine(Sum(b));
                Span<byte> c = [4, 5, 6];
                Console.WriteLine(Sum(c));
                ReadOnlySpan<int> d = [10, 20, 30];
                Console.WriteLine(d[1]);
                Span<int> e = [10, 20, count];
                Console.WriteLine(e[2]);
                Console.WriteLine(SumP(1, 2, count));
                Console.WriteLine(SumP(1, 2, 3));
                Console.WriteLine(SumI(1, 2, 3));
                Console.WriteLine(SumP());
                Buf8 buf = default;
                buf[0] = 7;
                buf[3] = 9;
                int i = count & 7;
                buf[i] = 11;
                Console.WriteLine(buf[3] + buf[i]);
                Span<byte> bs = buf;
                Console.WriteLine(Sum(bs));
                foreach (var x in buf) Console.Write(x);
                Console.WriteLine(Sum(buf));
                Console.WriteLine(Sum(buf[1..4]));
                ReadOnlySpan<char> t = ['a', 'b', (char)count];
                Console.WriteLine(t.Length);
                Span<byte> empty = [];
                Console.WriteLine(empty.Length);
            }
        }
        """;

    public const string SpansPrinted = "80\r\n6\r\n15\r\n20\r\n77\r\n80\r\n6\r\n6\r\n0\r\n20\r\n27\r\n70090110027\r\n9\r\n3\r\n0\r\n";

    /// <summary>
    /// [InlineArray] structs of bools (a property over the element field, foreach), of structs (an element's field
    /// stored, params of the struct), of chars (20 of them), one in a struct's field, one in a static field, made by a method
    /// and returned, copied by value, a generic method's span of T (byte, long, a struct), 18 elements (past .NET's
    /// InlineArray16), a span of one, a params Span written to, spans of longs and of doubles (probe p2).
    /// </summary>
    public const string InlineArrays = """
        using System;
        using System.Runtime.CompilerServices;

        [InlineArray(4)]
        struct Flags { private bool _e0; public bool First => _e0; public void SetFirst(bool v) => _e0 = v; }

        struct Point { public short X; public short Y; public Point(short x, short y) { X = x; Y = y; } }

        [InlineArray(3)]
        struct Points { private Point _e0; }

        [InlineArray(20)]
        struct Text20 { private char _e0; }

        struct Packet
        {
            public byte Kind;
            public Buf4 Data;
            public int Tail;
        }

        [InlineArray(4)]
        struct Buf4 { private byte _e0; }

        static class Program
        {
            static byte Seed = 77;
            static Buf4 Stored;

            static int Sum(ReadOnlySpan<byte> s) { int t = 0; foreach (var b in s) t += b; return t; }
            static int SumPoints(params ReadOnlySpan<Point> s) { int t = 0; foreach (var p in s) t += p.X * 10 + p.Y; return t; }
            static void Fill(ref Buf4 b, byte v) { for (int i = 0; i < 4; i++) b[i] = (byte)(v + i); }
            static Buf4 Make(byte v) { Buf4 b = default; Fill(ref b, v); return b; }
            static T Second<T>(T a, T b, T c) { Span<T> s = [a, b, c]; return s[1]; }
            static int Count(params Span<int> s) { s[0] = 99; return s.Length + s[0]; }

            static void Main()
            {
                byte count = Seed;
                Flags f = default;
                f.SetFirst(true);
                f[2] = count > 3;
                Console.WriteLine(f.First);
                Console.WriteLine(f[1]);
                Console.WriteLine(f[2]);
                foreach (var x in f) Console.Write(x ? 1 : 0);
                Console.WriteLine();

                Points ps = default;
                ps[0] = new Point(1, 2);
                ps[1] = new Point(3, 4);
                ps[2].X = count;
                Console.WriteLine(ps[0].X + ps[1].Y + ps[2].X);
                Console.WriteLine(SumPoints(ps));
                Console.WriteLine(SumPoints(new Point(1, 1), new Point(2, count)));
                Console.WriteLine(SumPoints(new Point(5, 5)));

                Text20 t = default;
                for (int i = 0; i < 20; i++) t[i] = (char)('a' + i);
                ReadOnlySpan<char> ts = t;
                Console.WriteLine(ts.Length);
                Console.WriteLine(ts[19]);

                Packet p = default;
                p.Kind = 1;
                p.Data[3] = count;
                p.Tail = -1;
                Console.WriteLine(p.Data[3] + p.Kind + p.Tail);
                Console.WriteLine(Sum(p.Data));

                Stored[1] = 5;
                Stored[2] = count;
                Console.WriteLine(Sum(Stored));

                var made = Make(10);
                var copy = made;
                copy[0] = 100;
                Console.WriteLine(Sum(made));
                Console.WriteLine(Sum(copy));

                Console.WriteLine(Second(count, (byte)2, (byte)3));
                Console.WriteLine(Second(1L, 2L * count, 3L));
                Console.WriteLine(Second(new Point(1, 2), new Point(count, 4), new Point(5, 6)).X);

                Span<byte> big = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, count];
                Console.WriteLine(Sum(big));
                ReadOnlySpan<int> one = [count];
                Console.WriteLine(one[0]);
                Console.WriteLine(Count(1, 2, count));
                Span<long> longs = [count, 2, 3];
                Console.WriteLine(longs[0] + longs[2]);
                Span<double> ds = [1.5, count, 2.25];
                Console.WriteLine(ds[0] + ds[1] + ds[2]);
            }
        }
        """;

    public const string InlineArraysPrinted = "True\r\nFalse\r\nTrue\r\n1010\r\n82\r\n816\r\n108\r\n55\r\n20\r\nt\r\n77\r\n77\r\n82\r\n46\r\n" +
        "136\r\n2\r\n154\r\n77\r\n230\r\n77\r\n102\r\n80\r\n80.75\r\n";

    /// <summary>ChipSharp.Hardware's buffers: Bytes16 indexed, sliced, its Length; Bytes8 filled through a span; Text16 as text; Bytes256; Text32 (probe p5, without its buses).</summary>
    public const string Buffers = """
        using System;
        using ChipSharp.Hardware;

        static class Program
        {
            static byte Seed = 77;

            static int Sum(ReadOnlySpan<byte> s) { int t = 0; foreach (var b in s) t += b; return t; }

            static void Main()
            {
                byte count = Seed;
                Bytes16 reply = default;
                reply[0] = 1;
                reply[15] = count;
                Console.WriteLine(Sum(reply));
                Console.WriteLine(Sum(reply[..4]));
                Console.WriteLine(Bytes16.Length);
                Bytes8 small = default;
                Span<byte> view = small;
                view.Fill(3);
                Console.WriteLine(Sum(small));
                Text16 line = default;
                int n = 0;
                foreach (var c in "hello") line[n++] = c;
                ReadOnlySpan<char> text = line[..n];
                Console.WriteLine(text.Length);
                Console.WriteLine(text[4]);
                Bytes256 page = default;
                page[255] = 9;
                Console.WriteLine(Sum(page));
                Text32 t32 = default;
                Console.WriteLine(((ReadOnlySpan<char>)t32).Length);
            }
        }
        """;

    public const string BuffersPrinted = "78\r\n1\r\n16\r\n24\r\n5\r\no\r\n9\r\n32\r\n";

    /// <summary>
    /// What every chip with a console runs (probe p8): collection expressions of bytes, ushorts and ints, a constant
    /// table, params spans, an [InlineArray] of bools and one of structs, Bytes8 by ref and sliced, Bytes8 in a static
    /// field, an index of the run, Text16 sliced to text.
    /// </summary>
    public const string Mixed = """
        using System;
        using System.Runtime.CompilerServices;
        using ChipSharp.Hardware;

        [InlineArray(5)]
        struct Flags { private bool _e0; }

        struct Pair { public byte A; public ushort B; }

        [InlineArray(3)]
        struct Pairs { private Pair _e0; }

        static class Program
        {
            static volatile byte Seed = 77;
            static Bytes8 Kept;

            static int Sum(ReadOnlySpan<byte> s) { int t = 0; foreach (var b in s) t += b; return t; }
            static int Total(params ReadOnlySpan<byte> s) => Sum(s);
            static int Words(params ReadOnlySpan<ushort> s) { int t = 0; foreach (var w in s) t += w; return t; }
            static void Fill(ref Bytes8 b, byte v) { for (int i = 0; i < Bytes8.Length; i++) b[i] = (byte)(v + i); }

            static void Main()
            {
                byte count = Seed;
                Span<byte> a = [1, 2, count];
                Console.WriteLine(Sum(a));
                ReadOnlySpan<byte> table = [10, 20, 30, 40];
                Console.WriteLine(Sum(table));
                Span<ushort> w = [1000, count, 3];
                Console.WriteLine(w[0] + w[1] + w[2]);
                ReadOnlySpan<int> ints = [100000, 200000, 300000];
                Console.WriteLine(ints[2]);
                Console.WriteLine(Total(1, 2, count));
                Console.WriteLine(Total(count));
                Console.WriteLine(Total());
                Console.WriteLine(Words(500, count));
                Flags f = default;
                f[1] = true;
                f[4] = count > 3;
                int on = 0;
                foreach (var x in f) if (x) on++;
                Console.WriteLine(on);
                Pairs p = default;
                p[0].A = 1;
                p[2].B = count;
                Console.WriteLine(p[0].A + p[2].B);
                Bytes8 b = default;
                Fill(ref b, count);
                Console.WriteLine(Sum(b));
                Console.WriteLine(Sum(b[2..5]));
                Kept[7] = count;
                Console.WriteLine(Sum(Kept));
                int i = count & 7;
                b[i] = 0;
                Console.WriteLine(Sum(b));
                Text16 line = default;
                line[0] = 'o';
                line[1] = 'k';
                ReadOnlySpan<char> t = line[..2];
                Console.WriteLine(t.Length);
                Console.WriteLine(t[1]);
                Console.WriteLine("end");
            }
        }
        """;

    public const string MixedPrinted =
        "80\r\n100\r\n1080\r\n300000\r\n80\r\n77\r\n0\r\n577\r\n2\r\n78\r\n644\r\n240\r\n77\r\n562\r\n2\r\nk\r\nend\r\n";

    /// <summary>
    /// A struct as bytes: MemoryMarshal.AsBytes over new Span&lt;T&gt;(ref value) and CreateReadOnlySpan, MemoryMarshal.Write
    /// into a Bytes16 and Read back; a collection expression with an element of the run (probe p10). The third byte is
    /// the temperature's low byte on a little-endian chip, 251, and its high byte on the big-endian STM8, 255.
    /// </summary>
    public const string Payloads = """
        using System;
        using System.Runtime.InteropServices;
        using ChipSharp.Hardware;

        struct Reading
        {
            public ushort Id;
            public short Temperature;
            public uint Time;
        }

        static class Program
        {
            static volatile short Seed = -5;

            static int Sum(ReadOnlySpan<byte> s) { int t = 0; foreach (var b in s) t += b; return t; }

            static void Main()
            {
                var reading = new Reading { Id = 1, Temperature = Seed, Time = 1000 };
                Span<byte> bytes = MemoryMarshal.AsBytes(new Span<Reading>(ref reading));
                Console.WriteLine(bytes.Length);
                Console.WriteLine(Sum(bytes));
                ReadOnlySpan<byte> view = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref reading, 1));
                Console.WriteLine(view[2]);
                Bytes16 packet = default;
                packet[0] = 7;
                MemoryMarshal.Write(packet[1..], in reading);
                Console.WriteLine(Sum(packet));
                var back = MemoryMarshal.Read<Reading>(packet[1..]);
                Console.WriteLine(back.Temperature);
                Span<byte> header = [2, (byte)Seed, 3];
                Console.WriteLine(Sum(header));
            }
        }
        """;

    public const string PayloadsPrinted = "8\r\n742\r\n251\r\n749\r\n-5\r\n256\r\n";

    /// <summary>
    /// Inline arrays and collection expressions of references (probe p11): a span of strings, params strings, an
    /// [InlineArray] of strings, one in a class's field kept through 2000 objects and a collection, a span of objects.
    /// </summary>
    public const string Objects = """
        using System;
        using System.Runtime.CompilerServices;

        [InlineArray(3)]
        struct Names { private string _e0; }

        class Node { public int Value; public Node(int v) { Value = v; } }

        class Holder { public Names Kept; }

        static class Program
        {
            static volatile int Seed = 5;

            static int Len(params ReadOnlySpan<string> s) { int t = 0; foreach (var x in s) t += x.Length; return t; }

            static void Main()
            {
                string made = "x" + Seed;
                ReadOnlySpan<string> names = ["ab", "cde", made];
                Console.WriteLine(Len(names));
                Console.WriteLine(Len("a", made, "bcd"));
                Names n = default;
                n[0] = made;
                n[2] = "zz";
                Console.WriteLine(n[0] + n[2]);
                var h = new Holder();
                h.Kept[1] = "kept" + Seed;
                for (int i = 0; i < 2000; i++) { var garbage = new Node(i); _ = garbage.Value.ToString(); }
                GC.Collect();
                Console.WriteLine(h.Kept[1]);
                Span<Node> nodes = [new Node(1), new Node(Seed)];
                GC.Collect();
                Console.WriteLine(nodes[0].Value + nodes[1].Value);
            }
        }
        """;

    public const string ObjectsPrinted = "7\r\n6\r\nx5zz\r\nkept5\r\n6\r\n";

    /// <summary>Constant tables kept in locals and read twice (refused as "spans of pointers" before the wave), and an array as a span (probe p12).</summary>
    public const string Tables = """
        using System;

        static class Program
        {
            static volatile byte Seed = 2;

            static void Main()
            {
                ReadOnlySpan<byte> table = [10, 20, 30, 40];
                ReadOnlySpan<ushort> words = [1000, 2000, 3000];
                int i = Seed;
                Console.WriteLine(table[i] + table.Length);
                Console.WriteLine(words[i] + words[0]);
                ReadOnlySpan<byte> other = new byte[] { 5, 6, 7 };
                Console.WriteLine(other[i] + other.Length);
            }
        }
        """;

    public const string TablesPrinted = "34\r\n4000\r\n10\r\n";

    /// <summary>A buffer passed by value (the callee's change stays its own), and a spread, a runtime-size array (probe p13).</summary>
    public const string ByValueAndSpread = """
        using System;
        using ChipSharp.Hardware;

        static class Program
        {
            static volatile byte Seed = 2;

            static int Sum(ReadOnlySpan<byte> s) { int t = 0; foreach (var b in s) t += b; return t; }
            static int ByValue(Bytes8 b) { b[0] = 50; return Sum(b); }

            static void Main()
            {
                Bytes8 b = default;
                b[1] = Seed;
                Console.WriteLine(ByValue(b));
                Console.WriteLine(Sum(b));
                ReadOnlySpan<byte> head = [1, 2];
                Span<byte> joined = [.. head, Seed, 4];
                Console.WriteLine(Sum(joined));
            }
        }
        """;

    public const string ByValueAndSpreadPrinted = "52\r\n2\r\n9\r\n";

    /// <summary>An [InlineArray] of strings with members over its element field (a property, a ref property) (probe p16).</summary>
    public const string StringElements = """
        using System;
        using System.Runtime.CompilerServices;

        [InlineArray(3)]
        struct Names
        {
            private string _first;
            public void SetFirst(string s) => _first = s;
            public string First => _first;
            [System.Diagnostics.CodeAnalysis.UnscopedRef] public ref string FirstRef => ref _first;
        }

        static class Program
        {
            static volatile int Seed = 5;

            static void Main()
            {
                Names n = default;
                n.SetFirst("a" + Seed);
                n[1] = "b";
                Console.WriteLine(n.First + n[1] + n[0]);
                n.FirstRef = "c";
                Console.WriteLine(n[0]);
            }
        }
        """;

    public const string StringElementsPrinted = "a5ba5\r\nc\r\n";

    /// <summary>The programs the PC runs, by name, with what .NET prints.</summary>
    public static readonly IReadOnlyDictionary<string, (string Source, string Printed)> OnThePc =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["Spans"] = (Spans, SpansPrinted),
            ["InlineArrays"] = (InlineArrays, InlineArraysPrinted),
            ["Buffers"] = (Buffers, BuffersPrinted),
            ["Mixed"] = (Mixed, MixedPrinted),
            ["Payloads"] = (Payloads, PayloadsPrinted),
            ["Objects"] = (Objects, ObjectsPrinted),
            ["Tables"] = (Tables, TablesPrinted),
            ["ByValueAndSpread"] = (ByValueAndSpread, ByValueAndSpreadPrinted),
            ["StringElements"] = (StringElements, StringElementsPrinted),
        };

    /// <summary>
    /// <paramref name="source"/> (with ChipSharp.Hardware) built for <paramref name="target"/> as chipsharp build builds it,
    /// in <paramref name="folder"/>: the result.
    /// </summary>
    public static BuildResult Build(string source, string name, string target, string folder, bool verifyHeap = false)
    {
        var dll = NamesPrograms.Write(source, name, folder);
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, target),
            VerifyHeap = verifyHeap,
        });
    }

    /// <summary>What <paramref name="source"/> prints on .NET (ChipSharp.Hardware beside it).</summary>
    public static Task<ProgramRun> RunOnDotnetAsync(string source, string name, string folder) =>
        NamesPrograms.RunOnDotnetAsync(source, name, folder);

    /// <summary><paramref name="source"/> compiled with ChipSharp.Hardware, unloaded: its bytes.</summary>
    public static byte[] Compile(string source, string name) =>
        CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name);
}
