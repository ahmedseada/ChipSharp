using System.Globalization;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Simulators.Pdk14;
using ChipSharp.Toolchain.Padauk;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// The arithmetic helpers of ChipSharp's own Padauk code generator (padauk_cs_*.s, docs/contributing/padauk-backend.md,
/// "The arithmetic helpers"), on each core: every helper of 8, 16, 32 and 64 bits, assembled and linked with ChipSharp's
/// own assembler and linker (src/ChipSharp.Toolchain.Padauk), then called in chipsim's core with edge and random
/// operands, against .NET's own result; and the stack each takes, as the document says. The words and cycles of each
/// are written to the test's output.
/// </summary>
public sealed class PadaukHelperTests(ITestOutputHelper output)
{
    /// <summary>The operations, each a helper of 8, 16, 32 and 64 bits: __cs_&lt;operation&gt;&lt;bits&gt;.</summary>
    private static readonly string[] Operations = ["mul", "divu", "modu", "divs", "mods", "shl", "shru", "shrs"];

    /// <summary>The stack each helper takes, return address included, in bytes: the document's table.</summary>
    private static readonly Dictionary<string, int> Stack = new(StringComparer.Ordinal)
    {
        ["mul"] = 2, ["divu"] = 2, ["modu"] = 4, ["divs"] = 8, ["mods"] = 8, ["shl"] = 2, ["shru"] = 2, ["shrs"] = 2,
    };

    [Fact]
    public void The_helpers_are_in_the_library_for_the_toolchain_padauk_only()
    {
        var sdcc = PadaukBoards.Targets.Load("pfs154-bare");

        var files = new PadaukRuntime().Startup(sdcc).Files.Select(file => file.FileName).ToList();

        Assert.Equal(25, PadaukRuntime.HelperFileNames.Count);
        Assert.DoesNotContain(files, name => name.StartsWith("padauk_cs_", StringComparison.Ordinal));
        Assert.All(PadaukRuntime.HelperFileNames, name => Assert.Contains(".module " + name[..^2] + "\n",
            PadaukRuntime.Source(name).Content.ReplaceLineEndings("\n"), StringComparison.Ordinal));
    }

    /// <summary>
    /// Every helper on <paramref name="core"/>: the edge operands of each width (0, 1, 2, all ones, the smallest and
    /// largest signed, alternating bits, a power of 2) in every pair, and 300 random pairs, half with a small divisor;
    /// every count for the shifts. The result in __cs_x is .NET's, the bytes of x above the width are untouched, and the
    /// stack never goes deeper than the document says.
    /// </summary>
    [Theory]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(15)]
    public void Every_helper_gives_dotnets_result_on_each_core(int core)
    {
        var image = Build(core);
        var random = new Random(core);
        foreach (var bits in new[] { 8, 16, 32, 64 })
        {
            var mask = bits == 64 ? ulong.MaxValue : (1UL << bits) - 1;
            ulong[] edges = [0, 1, 2, mask, mask >> 1, (mask >> 1) + 1, 0x5555555555555555 & mask, 0xAAAAAAAAAAAAAAAA & mask,
                1UL << (bits / 2), 3, mask - 1];
            List<(ulong X, ulong Y)> pairs = [.. edges.SelectMany(x => edges.Select(y => (x, y)))];
            for (var i = 0; i < 300; i++)
            {
                var x = (ulong)random.NextInt64() ^ ((ulong)random.Next() << 40);
                var y = (ulong)random.NextInt64() ^ ((ulong)random.Next() << 40);
                pairs.Add((x & mask, (i % 2 == 0 ? y >> random.Next(bits) : y) & mask));
            }

            foreach (var operation in Operations)
            {
                var name = string.Create(CultureInfo.InvariantCulture, $"__cs_{operation}{bits}");
                var cycles = new List<int>();
                var shift = operation.StartsWith("sh", StringComparison.Ordinal);
                // a shift: each edge value by every count, each random one by a random count
                List<(ulong X, ulong Y, int Count)> cases = shift
                    ?
                    [
                        .. edges.SelectMany(x => Enumerable.Range(0, bits).Select(count => (x, 0UL, count))),
                        .. pairs.Skip(edges.Length * edges.Length).Select(pair => (pair.X, 0UL, random.Next(bits))),
                    ]
                    : [.. pairs.Select(pair => (pair.X, pair.Y, 0))];
                foreach (var (x, y, count) in cases)
                {
                    if (Expected(operation, bits, x, y, count) is not { } expected)
                    {
                        continue;
                    }

                    var (result, used, depth) = image.Call(name, x, y, count, bits);
                    Assert.True(expected == result, string.Create(CultureInfo.InvariantCulture,
                        $"PDK{core} {name}: x 0x{x:x}, y 0x{y:x}, count {count}: 0x{result:x}, .NET 0x{expected:x}"));
                    Assert.True(depth <= Stack[operation], $"PDK{core} {name}: {depth} bytes of stack");
                    cycles.Add(used);
                }

                output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"PDK{core} {name,-12} {image.Words[name],3} words (its file's), cycles {cycles.Min()}-{cycles.Max()}, " +
                    $"{cycles.Average():0} on average of {cycles.Count}"));
            }
        }
    }

    /// <summary>
    /// What .NET gives for <paramref name="operation"/> of <paramref name="bits"/> bits on <paramref name="x"/> and
    /// <paramref name="y"/> (or <paramref name="count"/>), unsigned in the width; null where the caller may not call it
    /// (a divisor of 0, the smallest value by -1).
    /// </summary>
    private static ulong? Expected(string operation, int bits, ulong x, ulong y, int count)
    {
        var mask = bits == 64 ? ulong.MaxValue : (1UL << bits) - 1;
        long Signed(ulong value) => bits == 64 ? (long)value : (long)(value << (64 - bits)) >> (64 - bits);
        var min = 1UL << (bits - 1);
        if (operation is "divu" or "modu" or "divs" or "mods" && (y == 0 || (operation is "divs" or "mods" && x == min && y == mask)))
        {
            return null;
        }

        var result = operation switch
        {
            "mul" => x * y,
            "divu" => x / y,
            "modu" => x % y,
            "divs" => (ulong)(Signed(x) / Signed(y)),
            "mods" => (ulong)(Signed(x) % Signed(y)),
            "shl" => x << count,
            "shru" => x >> count,
            _ => (ulong)(Signed(x) >> count),
        };
        return result & mask;
    }

    /// <summary>
    /// Every helper file and a harness of p (the pseudo-register, at RAM 0, which the start-up defines) assembled with
    /// ChipSharp's own assembler for <paramref name="core"/> and linked with its linker, then loaded into chipsim's core.
    /// </summary>
    private static HelperImage Build(int core)
    {
        var pdk = PdkCore.All.Single(each => each.Number == core);
        var assembler = new PdkAssembler(pdk);
        List<PdkLinkInput> inputs =
        [
            new(assembler.Assemble("harness.s", "    .module harness\n    .area PREG\np::\n    .ds 2\n")),
            .. PadaukRuntime.HelperFileNames.Select(name => new PdkLinkInput(assembler.Assemble(name, PadaukRuntime.Source(name).Content))),
        ];
        var program = new PdkLinker(pdk).Link(inputs);
        var rom = Enumerable.Repeat(pdk.BlankWord, pdk.ProgramWords).ToArray();
        for (var i = 0; i < program.Image.Count; i++)
        {
            rom[i] = program.Image[i] ?? pdk.BlankWord;
        }

        // each helper's words: its file's CODE
        var words = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var placement in program.Placements.Where(placement => placement.Area == "CODE"))
        {
            var name = Path.GetFileNameWithoutExtension(placement.File);
            var bits = name[name.IndexOfAny("0123456789".ToCharArray())..];
            foreach (var operation in Operations.Where(operation => name.EndsWith("_" + operation + bits, StringComparison.Ordinal)
                || (operation == "modu" && name.EndsWith("_divu" + bits, StringComparison.Ordinal))
                || (operation == "mods" && name.EndsWith("_divs" + bits, StringComparison.Ordinal))))
            {
                words["__cs_" + operation + bits] = placement.Size;
            }
        }

        return new HelperImage(new Pdk14Cpu(rom, new byte[pdk.RamBytes], new NoIo(), pdk),
            program.Symbols.ToDictionary(symbol => symbol.Key, symbol => symbol.Value.Address), words);
    }

    /// <summary>The helpers linked, in chipsim's core, called one at a time as the code generator calls them.</summary>
    private sealed class HelperImage(Pdk14Cpu cpu, IReadOnlyDictionary<string, int> symbols, IReadOnlyDictionary<string, int> words)
    {
        /// <summary>Where the stack starts for a call: above the cells, room for the deepest helper below the RAM's end.</summary>
        private const int StackBase = 32;

        /// <summary>The words of each helper's file.</summary>
        public IReadOnlyDictionary<string, int> Words => words;

        /// <summary>
        /// <paramref name="helper"/> on x and y (and A = <paramref name="count"/>), the bytes above <paramref name="bits"/>
        /// of x a pattern to keep: x's result, the cycles from the call to the return, and the deepest stack.
        /// </summary>
        public (ulong Result, int Cycles, int Depth) Call(string helper, ulong x, ulong y, int count, int bits)
        {
            var ram = cpu.Ram;
            int cellX = symbols["__cs_x"], cellY = symbols["__cs_y"];
            var keep = bits == 64 ? 0 : 0x9C9C9C9C9C9C9C9CUL & ~((1UL << bits) - 1);
            for (var i = 0; i < 8; i++)
            {
                ram[cellX + i] = (byte)((x | keep) >> (8 * i));
                ram[cellY + i] = (byte)(y >> (8 * i));
            }

            // as call does: the return address (word 0, the harness's stopsys) at SP, SP + 2
            ram[StackBase] = 0;
            ram[StackBase + 1] = 0;
            cpu.Sp = (byte)(StackBase + 2);
            cpu.Pc = symbols[helper];
            cpu.A = (byte)count;
            cpu.Flags = 0x0f;
            int cycles = 2, depth = 2;
            while (cpu.Pc != 0 || cpu.Sp != StackBase)
            {
                cycles += cpu.Step();
                depth = Math.Max(depth, cpu.Sp - StackBase);
                Assert.True(cycles < 100_000, $"{helper} runs on at pc 0x{cpu.Pc:x3}");
            }

            var result = 0UL;
            for (var i = 0; i < 8; i++)
            {
                result |= (ulong)ram[cellX + i] << (8 * i);
            }

            Assert.True((result & keep) == keep && (bits == 64 || (result & ~((1UL << bits) - 1)) == keep),
                $"{helper} changed x above its {bits} bits: 0x{result:x}");
            return (bits == 64 ? result : result & ((1UL << bits) - 1), cycles, depth);
        }
    }

    /// <summary>No I/O: the helpers touch only FLAG and SP, which the core keeps itself.</summary>
    private sealed class NoIo : IPdk14Io
    {
        public ushort Timer16 { get; set; }

        public byte Read(int address) => 0;

        public void Write(int address, byte value)
        {
        }

        public void ResetWatchdog()
        {
        }
    }
}
