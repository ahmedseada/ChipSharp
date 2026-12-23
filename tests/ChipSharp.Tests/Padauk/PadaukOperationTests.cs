using System.Globalization;
using System.Text;
using ChipSharp.Ir;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Devices;
using ChipSharp.Targets;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// Every TIR operation the own Padauk code generator compiles, at 8, 16, 32 and 64 bits, against .NET's own result: a
/// program (TIR, built here) reads pairs of operands from two constant tables in a loop, works each operation out on
/// them (both read from the tables, the right one or the left one a constant, in a slot updated in place, through a
/// function's parameters), and writes each result on the console (Console.WriteLine of a uint; a long's two halves),
/// which chipsim reads; the expected text is .NET's. Edge operands (0, 1, -1, the smallest and largest, alternating
/// bits) and random ones, both signednesses, on the PFS154 (PDK14), and some on the PMS150C (PDK13) and PFS173 (PDK15).
/// </summary>
public sealed class PadaukOperationTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>The operations of each program: a group of operations at one width.</summary>
    public static TheoryData<int, string> Groups()
    {
        var data = new TheoryData<int, string>();
        foreach (var bits in new[] { 8, 16, 32, 64 })
        {
            foreach (var group in new[] { "add", "logic", "mul", "div", "rem", "shift", "signed", "unsigned" })
            {
                data.Add(bits, group);
            }
        }

        return data;
    }

    [SdccTheory]
    [MemberData(nameof(Groups))]
    public void Each_operation_gives_dotnets_result_in_chipsim(int bits, string group) =>
        // 64 bits: the PFS173 (PDK15), whose 4K words hold the program's many 64-bit operations and the helpers
        Check(bits == 64 ? "pfs173-bare" : "pfs154-bare", bits, group);

    [SdccTheory]
    [InlineData("pms150c-bare", 8, "add")]
    [InlineData("pms150c-bare", 8, "unsigned")]
    [InlineData("pms150c-bare", 8, "signed")]
    [InlineData("pms150c-bare", 8, "shift")]
    [InlineData("pms150c-bare", 8, "logic")]
    [InlineData("pms150c-bare", 16, "signed")]
    [InlineData("pfs173-bare", 32, "add")]
    [InlineData("pfs173-bare", 32, "signed")]
    [InlineData("pfs173-bare", 16, "div")]
    public void The_PDK13_and_PDK15_give_the_same_results(string board, int bits, string group) => Check(board, bits, group);

    /// <summary>The conversions from one width, to every width, signed and unsigned, and from bool.</summary>
    [SdccTheory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(64)]
    public void Each_conversion_gives_dotnets_result_in_chipsim(int bits)
    {
        var type = TypeOf(bits);
        var values = bits == 1 ? [0, 1, 1, 0] : Operands(bits, 12, seed: bits);
        var module = new TirModule("Convert" + bits.ToString(CultureInfo.InvariantCulture));
        var writer = new ProgramWriter(module, type, values, values);
        var expected = new StringBuilder();
        foreach (var to in new[] { 8, 16, 32, 64 })
        {
            foreach (var unsigned in new[] { false, true })
            {
                writer.Variant((block, x, _) => block.Append(new TirConvert(x, TypeOf(to), unsigned)), TypeOf(to));
            }
        }

        writer.Finish();
        foreach (var x in values)
        {
            foreach (var to in new[] { 8, 16, 32, 64 })
            {
                foreach (var unsigned in new[] { false, true })
                {
                    var value = bits == 1 ? x : unsigned ? (long)Unsigned(x, bits) : Signed(x, bits);
                    Write(expected, Truncate(value, to), to);
                }
            }
        }

        Run("pfs154-bare", module, expected.ToString());
    }

    private void Check(string board, int bits, string group)
    {
        var type = TypeOf(bits);
        var xs = Operands(bits, 10, seed: bits * 31 + group.Length);
        var ys = Operands(bits, 10, seed: bits * 17 + group.Length * 3).ToArray();
        if (group is "div" or "rem")
        {
            // no division by 0, nor the smallest value by -1: the TIR checks those before
            for (var i = 0; i < ys.Length; i++)
            {
                if (Truncate(ys[i], bits) == 0 || (Signed(ys[i], bits) == -1 && Signed(xs[i], bits) == SignedMin(bits)))
                {
                    ys[i] = 3;
                }
            }
        }

        if (group == "shift")
        {
            for (var i = 0; i < ys.Length; i++)
            {
                ys[i] = (long)(Unsigned(ys[i], bits) % (ulong)bits);
            }
        }

        var module = new TirModule($"Ops{bits}{group}");
        var writer = new ProgramWriter(module, type, xs, ys);
        // a chip of 1K words (the PDK13's) or a wide type: fewer constants, so that the program fits
        var small = board.StartsWith("pms150c", StringComparison.Ordinal);
        var cases = Cases(bits, group, small ? 1 : bits >= 32 ? 3 : 5).Where(c => !(small && c.Called && bits > 8)).ToList();
        foreach (var c in cases)
        {
            writer.Add(c);
        }

        writer.Finish();
        var expected = new StringBuilder();
        for (var i = 0; i < xs.Count; i++)
        {
            foreach (var c in cases)
            {
                var left = c.Left ?? xs[i];
                var right = c.Right ?? ys[i];
                if (c.Binary is { } op)
                {
                    Write(expected, Expected(op, left, right, bits), bits);
                }
                else
                {
                    Write(expected, Expected(c.Compare!.Value, left, right, bits) ? 1 : 0, 8);
                }
            }
        }

        Run(board, module, expected.ToString());
    }

    /// <summary>One operation: on the operands from the tables, or with a constant on one side, maybe in place or called.</summary>
    internal sealed record Case(TirBinaryOp? Binary, TirCompareOp? Compare, long? Left, long? Right, bool InPlace = false,
        bool Called = false);

    private static List<Case> Cases(int bits, string group, int most)
    {
        var all = bits == 64 ? -1L : (1L << bits) - 1;
        long[] constants = group switch
        {
            "add" => [1, 3, 0x100, all, 0x7f, SignedMin(bits) + 1],
            "logic" => [0x0f, 0xff, all, 0x80, 0x5a5a],
            "mul" => [3, 10, 8, all, 0x101],
            "div" or "rem" => [2, 7, 16, all, 10],
            "shift" => [1, 7, 9, 3, 8, bits - 1],
            _ => [0, 1, all, SignedMin(bits), SignedMin(bits) - 1, 100],
        };
        var ops = group switch
        {
            "add" => new[] { TirBinaryOp.Add, TirBinaryOp.Sub },
            "logic" => [TirBinaryOp.And, TirBinaryOp.Or, TirBinaryOp.Xor],
            "mul" => [TirBinaryOp.Mul],
            "div" => [TirBinaryOp.Div, TirBinaryOp.DivUnsigned],
            "rem" => [TirBinaryOp.Rem, TirBinaryOp.RemUnsigned],
            "shift" => [TirBinaryOp.Shl, TirBinaryOp.Shr, TirBinaryOp.ShrUnsigned],
            _ => [],
        };
        var compares = group switch
        {
            "signed" => new[] { TirCompareOp.Eq, TirCompareOp.Ne, TirCompareOp.Lt, TirCompareOp.Le, TirCompareOp.Gt, TirCompareOp.Ge },
            "unsigned" => [TirCompareOp.LtUnsigned, TirCompareOp.LeUnsigned, TirCompareOp.GtUnsigned, TirCompareOp.GeUnsigned],
            _ => [],
        };
        var cases = new List<Case>();
        foreach (var op in ops)
        {
            cases.Add(new Case(op, null, null, null));
            cases.Add(new Case(op, null, null, null, Called: true));
            foreach (var k in constants.Take(most))
            {
                var constant = Truncate(k, bits);
                if (op is TirBinaryOp.Div or TirBinaryOp.Rem or TirBinaryOp.DivUnsigned or TirBinaryOp.RemUnsigned
                    && (constant == 0 || (Signed(constant, bits) == -1 && op is TirBinaryOp.Div or TirBinaryOp.Rem)))
                {
                    continue;
                }

                if (op is TirBinaryOp.Shl or TirBinaryOp.Shr or TirBinaryOp.ShrUnsigned)
                {
                    constant %= bits;
                }

                cases.Add(new Case(op, null, null, constant));
                cases.Add(new Case(op, null, null, constant, InPlace: true));
                if (op is not (TirBinaryOp.Shl or TirBinaryOp.Shr or TirBinaryOp.ShrUnsigned or TirBinaryOp.Div
                    or TirBinaryOp.Rem or TirBinaryOp.DivUnsigned or TirBinaryOp.RemUnsigned))
                {
                    cases.Add(new Case(op, null, constant, null));
                }
            }

            if (op is TirBinaryOp.Add or TirBinaryOp.Sub or TirBinaryOp.And or TirBinaryOp.Or or TirBinaryOp.Xor)
            {
                cases.Add(new Case(op, null, null, null, InPlace: true));
            }
        }

        foreach (var op in compares)
        {
            cases.Add(new Case(null, op, null, null));
            cases.Add(new Case(null, op, null, null, Called: true));
            foreach (var k in constants.Take(most))
            {
                cases.Add(new Case(null, op, null, Truncate(k, bits)));
                cases.Add(new Case(null, op, Truncate(k, bits), null));
            }
        }

        return cases;
    }

    /// <summary>Builds the program: two constant tables, a loop over their pairs, the operations, the console.</summary>
    private sealed class ProgramWriter
    {
        private readonly TirModule _module;
        private readonly TirType _type;
        private readonly TirFunction _write;
        private readonly TirGlobal _xs;
        private readonly TirGlobal _ys;
        private readonly TirFunction _main;
        private readonly TirSlot _i;
        private readonly TirBlock _body;
        private readonly TirValue _x;
        private readonly TirValue _y;
        private readonly int _count;
        private int _functions;

        public ProgramWriter(TirModule module, TirType type, IReadOnlyList<long> xs, IReadOnlyList<long> ys)
        {
            _module = module;
            _type = type;
            _count = xs.Count;
            _write = module.AddExternalFunction("ChipSharp.Runtime.WriteLineUInt32", TirType.Void, ("value", TirType.I32));
            _xs = module.AddArray("xs", new TirArrayType(type, xs.Count), xs.Select(Constant), isConstant: true);
            _ys = module.AddArray("ys", new TirArrayType(type, ys.Count), ys.Select(Constant), isConstant: true);
            _main = module.AddFunction("Program.Main", TirType.Void);
            module.EntryPoint = _main;
            _i = _main.AddSlot("i", TirType.I8);
            var entry = _main.AddBlock("entry");
            entry.Append(new TirStore(_i, entry.Append(new TirConst(TirType.I8, 0))));
            var loop = _main.AddBlock("loop");
            entry.Append(new TirJump(loop));
            _body = _main.AddBlock("body");
            var done = _main.AddBlock("done");
            var i = loop.Append(new TirLoad(_i));
            var more = loop.Append(new TirCompare(TirCompareOp.LtUnsigned, i, loop.Append(new TirConst(TirType.I8, _count))));
            loop.Append(new TirBranch(more, _body, done));
            done.Append(new TirReturn());
            var index = _body.Append(new TirConvert(_body.Append(new TirLoad(_i)), TirType.I32, unsigned: true));
            _x = _body.Append(new TirPointerLoad(type, _body.Append(new TirElementAddress(
                _body.Append(new TirGlobalAddress(_xs)), type, index))));
            _y = _body.Append(new TirPointerLoad(type, _body.Append(new TirElementAddress(
                _body.Append(new TirGlobalAddress(_ys)), type, index))));
        }

        private TirConst Constant(long value) => _type == TirType.Bool
            ? new TirConst(value != 0)
            : new TirConst(_type, Truncate(value, TirRangeBits(_type)));

        private static int TirRangeBits(TirType type) => type.Kind switch
        {
            TirTypeKind.I8 => 8,
            TirTypeKind.I16 => 16,
            TirTypeKind.I32 => 32,
            _ => 64,
        };

        public void Add(Case c)
        {
            var result = c.Binary is not null ? _type : TirType.Bool;
            if (c.Called)
            {
                var function = _module.AddFunction($"Program.Op{_functions++}", result, ("x", _type), ("y", _type));
                var block = function.AddBlock("entry");
                block.Append(new TirReturn(Make(block, c, function.Parameters[0], function.Parameters[1])));
                Write(_body.Append(new TirCall(function, [_x, _y])), result);
                return;
            }

            var left = c.Left is { } l ? _body.Append(Constant(l)) : _x;
            var right = c.Right is { } r ? _body.Append(Constant(r)) : _y;
            if (c.InPlace)
            {
                var slot = _main.AddSlot($"s{_functions++}", _type);
                _body.Append(new TirStore(slot, left));
                var value = Make(_body, c, _body.Append(new TirLoad(slot)), right);
                _body.Append(new TirStore(slot, value));
                Write(_body.Append(new TirLoad(slot)), result);
                return;
            }

            Write(Make(_body, c, left, right), result);
        }

        public void Variant(Func<TirBlock, TirValue, TirValue, TirValue> make, TirType result) =>
            Write(make(_body, _x, _y), result);

        private static TirValue Make(TirBlock block, Case c, TirValue left, TirValue right) => c.Binary is { } op
            ? block.Append(new TirBinary(op, left, right))
            : block.Append(new TirCompare(c.Compare!.Value, left, right));

        private void Write(TirValue value, TirType type)
        {
            if (type == TirType.I64)
            {
                _body.Append(new TirCall(_write, [_body.Append(new TirConvert(value, TirType.I32))]));
                var high = _body.Append(new TirBinary(TirBinaryOp.ShrUnsigned, value, _body.Append(new TirConst(TirType.I64, 32))));
                _body.Append(new TirCall(_write, [_body.Append(new TirConvert(high, TirType.I32))]));
                return;
            }

            _body.Append(new TirCall(_write, [type == TirType.I32 ? value : _body.Append(new TirConvert(value, TirType.I32, true))]));
        }

        public void Finish()
        {
            var i = _body.Append(new TirLoad(_i));
            _body.Append(new TirStore(_i, _body.Append(new TirBinary(TirBinaryOp.Add, i, _body.Append(new TirConst(TirType.I8, 1))))));
            _body.Append(new TirJump(_main.Blocks[1]));
            TirVerifier.Verify(_module);
        }
    }

    private void Run(string board, TirModule module, string expected)
    {
        var target = Targets.Load(board);
        var program = PadaukOwnBuild.Link(module, target, _scratch, module.Name);
        var lines = expected.Split('\n').Length;
        var run = Simulation.Run(new SimulationOptions
        {
            Chip = PadaukBoards.Chip(board), Image = program.Ihx, Milliseconds = 200 + lines * 4,
            Console = new PinConsoleOption("PA7", PadaukRuntime.ConsoleOf(target).Baud),
        });
        var text = Encoding.UTF8.GetString(run.SerialOf(PinConsole.Name));
        if (text != expected)
        {
            output.WriteLine(program.ToString());
            var want = expected.Split("\r\n");
            var got = text.Split("\r\n");
            var first = Enumerable.Range(0, Math.Min(want.Length, got.Length)).FirstOrDefault(i => want[i] != got[i], -1);
            Assert.Fail($"{module.Name} on {board}: line {first}: expected {(first >= 0 ? want[first] : "?")}, got " +
                $"{(first >= 0 ? got[first] : "?")} ({got.Length} lines of {want.Length})\n{run}");
        }

        output.WriteLine($"{module.Name} on {board}: {program.Words} words, {program.Ram} bytes of RAM, {lines} lines");
    }

    private static TirType TypeOf(int bits) => bits switch
    {
        1 => TirType.Bool,
        8 => TirType.I8,
        16 => TirType.I16,
        32 => TirType.I32,
        _ => TirType.I64,
    };

    /// <summary>The edge operands of a width, then random ones.</summary>
    private static List<long> Operands(int bits, int count, int seed)
    {
        var random = new Random(seed);
        List<long> edges = [0, 1, -1, SignedMin(bits), SignedMin(bits) - 1, 0x5555555555555555, unchecked((long)0xaaaaaaaaaaaaaaaa), 2];
        var values = edges.Select(v => Truncate(v, bits)).ToList();
        while (values.Count < count)
        {
            values.Add(Truncate(random.NextInt64(long.MinValue, long.MaxValue), bits));
        }

        return [.. values.Take(count).OrderBy(_ => random.Next())];
    }

    private static long SignedMin(int bits) => bits == 64 ? long.MinValue : -(1L << (bits - 1));

    /// <summary>The low bits of a value, read unsigned (a long for 64 bits, as its bits).</summary>
    private static long Truncate(long value, int bits) => bits >= 64 ? value : value & ((1L << bits) - 1);

    private static ulong Unsigned(long value, int bits) => bits >= 64 ? (ulong)value : (ulong)value & ((1UL << bits) - 1);

    private static long Signed(long value, int bits) => bits >= 64 ? value : (value << (64 - bits)) >> (64 - bits);

    private static long Expected(TirBinaryOp op, long x, long y, int bits)
    {
        var (sx, sy, ux, uy) = (Signed(x, bits), Signed(y, bits), Unsigned(x, bits), Unsigned(y, bits));
        var shift = (int)(uy % (ulong)bits);
        return Truncate(op switch
        {
            TirBinaryOp.Add => sx + sy,
            TirBinaryOp.Sub => sx - sy,
            TirBinaryOp.Mul => unchecked(sx * sy),
            TirBinaryOp.Div => sx / sy,
            TirBinaryOp.Rem => sx % sy,
            TirBinaryOp.DivUnsigned => (long)(ux / uy),
            TirBinaryOp.RemUnsigned => (long)(ux % uy),
            TirBinaryOp.And => sx & sy,
            TirBinaryOp.Or => sx | sy,
            TirBinaryOp.Xor => sx ^ sy,
            TirBinaryOp.Shl => (long)(ux << shift),
            TirBinaryOp.Shr => sx >> shift,
            _ => (long)(ux >> shift),
        }, bits);
    }

    private static bool Expected(TirCompareOp op, long x, long y, int bits)
    {
        var (sx, sy, ux, uy) = (Signed(x, bits), Signed(y, bits), Unsigned(x, bits), Unsigned(y, bits));
        return op switch
        {
            TirCompareOp.Eq => ux == uy,
            TirCompareOp.Ne => ux != uy,
            TirCompareOp.Lt => sx < sy,
            TirCompareOp.Le => sx <= sy,
            TirCompareOp.Gt => sx > sy,
            TirCompareOp.Ge => sx >= sy,
            TirCompareOp.LtUnsigned => ux < uy,
            TirCompareOp.LeUnsigned => ux <= uy,
            TirCompareOp.GtUnsigned => ux > uy,
            _ => ux >= uy,
        };
    }

    /// <summary>A result as the program writes it: its low 32 bits as a uint; a long's high 32 bits next.</summary>
    private static void Write(StringBuilder text, long value, int bits)
    {
        text.Append(((uint)Truncate(value, Math.Min(bits, 32))).ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        if (bits == 64)
        {
            text.Append(((uint)((ulong)value >> 32)).ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        }
    }
}
