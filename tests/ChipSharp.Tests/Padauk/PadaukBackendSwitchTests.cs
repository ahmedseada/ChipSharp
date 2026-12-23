using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// Which back end builds a Padauk program (W6f, docs/contributing/padauk-backend.md): ChipSharp's own ("own") or C and
/// SDCC ("sdcc"), from a target's <c>"padauk.backend"</c> or <c>--backend</c> (<see cref="PadaukBackends.Apply"/>). The
/// SDCC route gets the very target it got before, so it builds as before; "own" gets the own code generator and
/// toolchain; any other target refuses the option. And what <c>chipsharp check</c> refuses under "own" for now, each
/// message naming <c>--backend sdcc</c>: recursion, float, Registers.Write to the stack pointer.
/// </summary>
public sealed class PadaukBackendSwitchTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>Every Padauk board, its core's file (targets/arch/pdk13-15.json) the default's.</summary>
    public static TheoryData<string> PadaukBoards() =>
    [
        .. Shipped.Names.Where(name => name.EndsWith("-bare", StringComparison.Ordinal) || name.EndsWith("-bare-8mhz", StringComparison.Ordinal))
            .Where(name => name.StartsWith("pfs", StringComparison.Ordinal) || name.StartsWith("pms", StringComparison.Ordinal)),
    ];

    [Theory]
    [MemberData(nameof(PadaukBoards))]
    public void A_Padauk_board_names_its_back_end_and_the_SDCC_route_gets_the_very_target_it_got_before(string board)
    {
        var target = Shipped.Load(board);

        Assert.True(PadaukBackends.IsPadauk(target));
        Assert.Contains(target.Setting(PadaukBackends.Key), (string[])[PadaukBackends.Own, PadaukBackends.Sdcc]);
        Assert.Same(target, PadaukBackends.Apply(target, PadaukBackends.Sdcc));
        Assert.Equal(("c", "sdcc"), (target.Backend, target.Toolchain));       // what every Padauk file names

        var own = PadaukBackends.Apply(target, PadaukBackends.Own);
        Assert.Equal(("padauk", "padauk"), (own.Backend, own.Toolchain));
        Assert.Equal(("padauk", "padauk"), (own.Setting("backend"), own.Setting("toolchain")));
        Assert.True(PadaukBackends.IsOwn(own));
        Assert.Equal((target.Name, target.Runtime, target.Image, target.Flasher, target.PointerSize),
            (own.Name, own.Runtime, own.Image, own.Flasher, own.PointerSize));
        Assert.Equal(target.Memory, own.Memory);
        Assert.Equal(target.Setting("padauk.backend"), own.Setting("padauk.backend"));
        // the target file's own settings are not changed: the copy has its own
        Assert.Equal("c", target.Setting("backend"));
    }

    [Fact]
    public void A_board_file_that_says_own_builds_with_it_and_the_option_chooses_per_build()
    {
        var loader = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("own-pfs154", """{ "inherits": "pfs154-bare", "padauk": { "backend": "own" } }"""),
            ("odd-pfs154", """{ "inherits": "pfs154-bare", "padauk": { "backend": "llvm" } }""")));
        var own = loader.Load("own-pfs154");

        Assert.Equal("padauk", PadaukBackends.Apply(own, null).Backend);
        Assert.Same(own, PadaukBackends.Apply(own, "sdcc"));
        Assert.Equal("padauk", PadaukBackends.Apply(own, " OWN ").Toolchain);
        Assert.Equal("Target 'odd-pfs154': \"padauk.backend\" is 'llvm'; write \"own\" (ChipSharp's own code generator) or " +
            "\"sdcc\" (through C and SDCC).",
            Assert.Throws<ChipSharpException>(() => PadaukBackends.Apply(loader.Load("odd-pfs154"), null)).Message);
        Assert.Equal("--backend is 'gcc'; write \"own\" (ChipSharp's own code generator) or \"sdcc\" (through C and SDCC).",
            Assert.Throws<ChipSharpException>(() => PadaukBackends.Apply(own, "gcc")).Message);
    }

    [Theory]
    [InlineData("pico")]
    [InlineData("stm8s103-board")]
    [InlineData("uno")]
    public void Any_other_target_is_left_as_it_is_and_refuses_the_option(string name)
    {
        var target = Shipped.Load(name);

        Assert.False(PadaukBackends.IsPadauk(target));
        Assert.Same(target, PadaukBackends.Apply(target, null));
        Assert.Equal($"--backend own is for a Padauk target, and '{name}' is not one: it is built with its own backend " +
            $"(\"{target.Backend}\"). Leave --backend out.",
            Assert.Throws<ChipSharpException>(() => PadaukBackends.Apply(target, "own")).Message);
    }

    [Fact]
    public void Under_own_check_refuses_recursion_and_float_naming_the_SDCC_route_which_takes_both()
    {
        const string Program = """
            using ChipSharp.Hardware;

            class Program
            {
                static float scale = 1.5f;

                static int Factorial(int n) => n <= 1 ? 1 : n * Factorial(n - 1);

                static bool Even(int n) => n == 0 || Odd(n - 1);

                static bool Odd(int n) => n != 0 && Even(n - 1);

                static void Main()
                {
                    Pin.Output(4);
                    Pin.Write(4, Factorial(3) == 6 && Even(4));
                    Pin.Write(5, scale > 1);
                }
            }
            """;
        var assembly = InterruptCheckTests.Load(Program);
        var sdcc = Shipped.Load("pfs154-bare");
        var own = PadaukBackends.Apply(sdcc, PadaukBackends.Own);

        var refused = WholeProgramPass.Check(assembly, own);

        Assert.False(refused.IsSupported);
        var lines = refused.Groups.Select(group => group.Line).ToList();
        var recursion = Assert.Single(lines, line => line.StartsWith("A method that calls itself", StringComparison.Ordinal));
        Assert.StartsWith("A method that calls itself, directly or through others, is not built yet by ChipSharp's own Padauk " +
            "back end (the target 'pfs154-bare' builds with it: \"padauk.backend\" or --backend own): 3 places in ",
            recursion, StringComparison.Ordinal);
        Assert.EndsWith("Write it as a loop, or build it through C and SDCC, which take it: chipsharp build ... -t pfs154-bare " +
            "--backend sdcc.", recursion, StringComparison.Ordinal);
        var floats = Assert.Single(lines, line => line.StartsWith("float is not built yet", StringComparison.Ordinal));
        Assert.EndsWith("Compute in whole numbers (a value in tenths, for instance), or build it through C and SDCC, which " +
            "take it: chipsharp build ... -t pfs154-bare --backend sdcc.", floats, StringComparison.Ordinal);

        // the SDCC route takes both, as before
        Assert.True(WholeProgramPass.Check(assembly, sdcc).IsSupported);
    }

    /// <summary>
    /// The own back end proves the stack's depth from the program's words, assuming the program never moves the stack
    /// pointer itself: Registers.Write to its address (2, as a constant) is refused, naming the SDCC route, which takes it.
    /// Another register, and reading the stack pointer, stay as they are.
    /// </summary>
    [Fact]
    public void Under_own_check_refuses_Registers_Write_to_the_stack_pointer_naming_the_SDCC_route()
    {
        var assembly = InterruptCheckTests.Load("""
            using ChipSharp.Hardware;

            class Program
            {
                const uint StackPointer = 2;
                const uint Flags = 0;

                static void Main()
                {
                    var depth = Registers.Read(StackPointer);
                    Registers.Write(Flags, 0);
                    Registers.Write(StackPointer, depth - 2);
                }
            }
            """);
        var sdcc = Shipped.Load("pfs154-bare");

        var refused = WholeProgramPass.Check(assembly, PadaukBackends.Apply(sdcc, PadaukBackends.Own));

        Assert.False(refused.IsSupported);
        var line = Assert.Single(refused.Groups.Select(group => group.Line));
        Assert.StartsWith("Registers.Write to the stack pointer is not built by ChipSharp's own Padauk back end, which finds " +
            "the stack's depth when it builds the program (the target 'pfs154-bare' builds with it: \"padauk.backend\" or " +
            "--backend own): 1 place in ", line, StringComparison.Ordinal);
        Assert.EndsWith("Leave the stack pointer to the code ChipSharp writes, or build it through C and SDCC, which take it: " +
            "chipsharp build ... -t pfs154-bare --backend sdcc.", line, StringComparison.Ordinal);

        // the SDCC route takes it, as before
        Assert.True(WholeProgramPass.Check(assembly, sdcc).IsSupported);
    }

    [Fact]
    public void Under_own_a_program_without_recursion_or_float_is_checked_as_under_sdcc()
    {
        var assembly = InterruptCheckTests.Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static int Sum(int n)
                {
                    var total = 0;
                    for (var i = 1; i <= n; i++) total += Twice(i);
                    return total;
                }

                static int Twice(int n) => n * 2;

                static void Main()
                {
                    Pin.Output(4);
                    Pin.Write(4, Sum(4) == 20);
                }
            }
            """);

        Assert.True(WholeProgramPass.Check(assembly, PadaukBackends.Apply(Shipped.Load("pms150c-bare"), PadaukBackends.Own)).IsSupported);
    }
}
