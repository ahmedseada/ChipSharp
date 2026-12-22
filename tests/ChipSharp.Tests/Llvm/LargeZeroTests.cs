using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Llvm;

/// <summary>
/// The zero of a struct or an array of 1024 bytes or more is one llvm.memset, and a smaller one a store of zeroinitializer
/// as it was: for the slot at a method's entry, an array made again in a loop, and a default through an address; with the
/// element's alignment and a size as wide as the target's addresses; volatile where a try block writes the slot. And on the
/// simulated Pico and Uno what was filled and made again is zero, each kind.
/// </summary>
public sealed class LargeZeroTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Theory]
    [InlineData("pico", 32)]
    [InlineData("uno", 16)]
    [InlineData("host", 64)]
    public void From_1024_bytes_on_an_arrays_zero_is_a_memset_of_the_targets_address_width(string target, int width)
    {
        var below = Generate(Loop("byte", 1_023), target);
        Assert.DoesNotContain("@llvm.memset", below);
        Assert.Equal(2, Regex.Count(below, @"store \[1023 x i8\] zeroinitializer, ptr %"));       // at the entry, and in the loop

        var from = Generate(Loop("byte", 1_024), target);
        Assert.DoesNotContain("store [1024 x i8] zeroinitializer", from);
        Assert.Equal(2, Regex.Count(from, $@"call void @llvm\.memset\.p0\.i{width}\(ptr align 1 %s\.\S+, i8 0, i{width} 1024, i1 false\)"));
        Assert.Single(Regex.Matches(from, $@"(?m)^declare void @llvm\.memset\.p0\.i{width}\(ptr, i8, i{width}, i1 immarg\)"));
    }

    [Theory]
    [InlineData("short", 512, 2)]
    [InlineData("int", 256, 4)]
    [InlineData("long", 128, 8)]
    public void The_memset_has_the_elements_alignment_and_the_size_in_bytes(string element, int count, int alignment)
    {
        var text = Generate(Loop(element, count), "pico");

        Assert.Contains($"@llvm.memset.p0.i32(ptr align {alignment} %s.", text);
        Assert.Contains(", i8 0, i32 1024, i1 false)", text);
        Assert.DoesNotContain("@llvm.memset", Generate(Loop(element, count - 1), "pico"));
    }

    [Fact]
    public void A_default_through_an_address_is_a_memset_too()
    {
        var reference = Generate("""
            using System.Runtime.CompilerServices;

            class Program
            {
                [InlineArray(2048)]
                struct Big { byte _first; }

                static Big s_big;

                static void Main() => Clear(ref s_big);

                [MethodImpl(MethodImplOptions.NoInlining)]
                static void Clear(ref Big big) => big = default;
            }
            """, "pico");
        Assert.Matches(@"call void @llvm\.memset\.p0\.i32\(ptr align 1 %p\.big, i8 0, i32 2048, i1 false\)", reference);
    }

    [Fact]
    public void Into_a_slot_a_try_block_writes_the_programs_zero_is_volatile_and_the_entrys_is_not()
    {
        var module = new TirModule("Demo");
        var main = module.AddFunction("Program.Main", TirType.Void);
        module.EntryPoint = main;
        var type = new TirArrayType(TirType.I8, 2_048);
        var slot = main.AddSlot("big", type);
        slot.IsVolatile = true;
        var b = new TirBuilder(main.AddBlock("entry"));
        b.Store(slot, b.Zero(type));
        var address = b.AddressOf(slot);
        b.Store(address, b.Zero(type), isVolatile: true);
        b.Return();

        var text = new LlvmCodeGenerator().Generate(module, LlvmTargets.Pico).Files.Single().Content;

        Assert.Single(Regex.Matches(text, @"call void @llvm\.memset\.p0\.i32\(ptr align 1 %s\.big, i8 0, i32 2048, i1 false\)"));
        Assert.Single(Regex.Matches(text, @"call void @llvm\.memset\.p0\.i32\(ptr align 1 %s\.big, i8 0, i32 2048, i1 true\)"));
        // a volatile store through an address stays one: memset does not say how wide its writes are
        Assert.Single(Regex.Matches(text, @"store volatile \[2048 x i8\] zeroinitializer, ptr %s\.big, align 1"));
    }

    [SimulatorFact]
    public async Task On_the_Pico_what_was_filled_and_made_again_is_zero_in_every_kind_and_size()
    {
        var program = PicoBuild.Build(Zeros(1_024, 4_096, 16_384), "Zeros", _scratch, PicoBuild.Pico);

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 400);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(["1024: 0 0 0 0", "4096: 0 0 0 0", "16384: 0 0 0 0"],
            Encoding.ASCII.GetString(run.Uart0).Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
    }

    [AvrSimulatorFact]
    public async Task On_the_Uno_a_kilobyte_that_was_filled_and_made_again_is_zero()
    {
        var program = await ChipBuilds.CliBuildAsync("""
            using System;

            class Program
            {
                static void Main()
                {
                    var set = 0;
                    for (var round = 0; round < 3; round++)
                    {
                        var bytes = new byte[1024];
                        for (var i = 0; i < bytes.Length; i++)
                        {
                            set += bytes[i] != 0 ? 1 : 0;
                            bytes[i] = 255;
                        }
                    }

                    Console.WriteLine(set);
                }
            }
            """, "UnoZeros", "uno", _scratch, ".hex");

        var run = await AvrSimulator.RunAsync(program, 200);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("0", Encoding.ASCII.GetString(run.Usart0).Trim());
    }

    /// <summary>An array made three times in a loop, read and filled each time.</summary>
    private static string Loop(string element, int count) => $$"""
        using System;

        class Program
        {
            static void Main()
            {
                for (var round = 0; round < 3; round++)
                {
                    var values = new {{element}}[{{count}}];
                    Console.WriteLine((int)values[round]);
                    values[round] = 5;
                }
            }
        }
        """;

    /// <summary>For each size: an array in a loop, a stackalloc, a struct's default and one through a reference, each full before it is made again.</summary>
    private static string Zeros(params int[] sizes) => $$"""
        using System;
        using System.Runtime.CompilerServices;

        {{string.Concat(sizes.Select(size => $$"""

            static class Of{{size}}
            {
                [InlineArray({{size}})]
                struct Big { byte _first; }

                static Big s_big;

                public static void Run()
                {
                    Console.WriteLine($"{{size}}: {Array()} {Span()} {Default()} {Reference(ref s_big)}");
                }

                [MethodImpl(MethodImplOptions.NoInlining)]
                static int Array()
                {
                    var set = 0;
                    for (var round = 0; round < 3; round++)
                    {
                        var bytes = new byte[{{size}}];
                        set += Program.CountAndFill(bytes);
                    }

                    return set;
                }

                [MethodImpl(MethodImplOptions.NoInlining)]
                static int Span()
                {
                    Span<byte> dirty = stackalloc byte[{{size}}];
                    return Program.CountAndFill(dirty);
                }

                [MethodImpl(MethodImplOptions.NoInlining)]
                static int Default()
                {
                    var set = 0;
                    for (var round = 0; round < 3; round++)
                    {
                        Big big = default;
                        set += Program.CountAndFill(big);
                    }

                    return set;
                }

                [MethodImpl(MethodImplOptions.NoInlining)]
                static int Reference(ref Big big)
                {
                    Program.CountAndFill(big);
                    big = default;
                    return Program.CountAndFill(big);
                }
            }

            """))}}

        class Program
        {
            static void Main()
            {
                {{string.Concat(sizes.Select(size => $"Of{size}.Run(); "))}}
            }

            public static int CountAndFill(Span<byte> bytes)
            {
                var set = 0;
                for (var i = 0; i < bytes.Length; i++)
                {
                    set += bytes[i] != 0 ? 1 : 0;
                    bytes[i] = 255;
                }

                return set;
            }
        }
        """;

    private static string Generate(string source, string target)
    {
        var description = Targets.Load(target);
        var module = IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load(source), description));
        return string.Join('\n', new LlvmCodeGenerator().Generate(module, description).Files
            .Where(file => file.FileName.EndsWith(".ll", StringComparison.Ordinal)).Select(file => file.Content));
    }
}
