using ChipSharp.Abstractions;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The additions, comparisons and shifts LLVM 22.1.8 gets wrong on an AVR (r/avr-carry: AvrCarries and AvrOperands, ad8affa6
/// and d5dc25ed; r/avr-last-two: AvrComparisons and AvrRotates, c287aa40 and bba6053d), through the whole build: the programs
/// that printed wrong numbers on the Uno with no message print what .NET prints; the target's switch leaves LLVM's code as it
/// is; a build is the same the second time, when Zig has the compiles it printed from in a cache of its own; and what cannot be
/// put right stops the build, naming the function. AvrCarriesTests and its neighbours have what is read and written on text.
/// </summary>
public sealed class AvrArithmeticTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>Each program on .NET and on the simulated Uno: the same bytes, and those that are few word for word.</summary>
    [AvrSimulatorTheory]
    [InlineData("Third5", "2\n3\n4\n5\n")]
    [InlineData("Carry2", null)]
    [InlineData("Mix0", null)]
    [InlineData("Mix5", null)]
    [InlineData("Mix8", null)]
    [InlineData("Shp191", null)]
    [InlineData("Mix63", null)]
    [InlineData("Mix310", null)]
    [InlineData("Range", "2\n2\n1\n2\n1\n2\n2\n1\n")]
    [InlineData("Late", "-1\n-1\n-1\n-1\n0\n0\n0\n0\n")]
    [InlineData("Checked", null)]
    public async Task A_program_whose_sums_comparisons_or_shifts_were_wrong_prints_what_dotnet_prints(string name, string? expected)
    {
        var assembly = AvrFixRuns.Compile(Source(name), name);
        var dotnet = await HostRun.RunOnDotnetAsync(assembly, name, Path.Combine(_scratch, "dotnet"));
        var program = UnoBuild.Build(assembly, name, Path.Combine(_scratch, "uno"));

        var run = await AvrSimulator.RunAsync(program.Hex, 120_000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("the program has finished", run.Stopped);
        Assert.Equal(dotnet.Text, AvrFixRuns.Text(run.Usart0));
        if (expected is not null)
        {
            Assert.Equal(expected.ReplaceLineEndings("\r\n"), AvrFixRuns.Text(run.Usart0));
        }
        else if (name == "Carry2")
        {
            Assert.StartsWith("3103688\r\n", AvrFixRuns.Text(run.Usart0), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// "clang.lostProducts": "ignore" leaves these faults as LLVM writes them too: the switch by which a later LLVM is tried.
    /// While this LLVM has them, both programs are wrong with it; when one is right here, its repair may no longer be needed.
    /// </summary>
    [AvrSimulatorTheory]
    [InlineData("Third5")]
    [InlineData("Carry2")]
    [InlineData("Range")]
    public async Task Without_the_repairs_this_LLVM_still_gets_them_wrong(string name)
    {
        var assembly = AvrFixRuns.Compile(Source(name), name);
        var dotnet = await HostRun.RunOnDotnetAsync(assembly, name, Path.Combine(_scratch, "dotnet"));
        var target = AvrFixRuns.UnoWithLostProducts(Path.Combine(_scratch, "targets"), "ignore");

        var (program, _) = AvrFixRuns.BuildUno(assembly, name, Path.Combine(_scratch, "ignore"), target, useCache: false);
        var run = await AvrSimulator.RunAsync(program.Hex, 10_000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.NotEqual(dotnet.Text, AvrFixRuns.Text(run.Usart0));
    }

    /// <summary>
    /// Two builds with no build cache give the same image. Zig keeps the compiles it has done, and prints nothing for the
    /// same command again: the build reads LLVM's print of a suspect function, so each of its commands has a name of its own.
    /// </summary>
    [AvrTheory]
    [InlineData("Range")]
    [InlineData("Mix63")]
    public void A_second_build_without_the_build_cache_gives_the_same_image(string name)
    {
        var assembly = AvrFixRuns.Compile(Source(name), name);

        var (first, _) = AvrFixRuns.BuildUno(assembly, name, Path.Combine(_scratch, "first"), useCache: false);
        var (second, _) = AvrFixRuns.BuildUno(assembly, name, Path.Combine(_scratch, "second"), useCache: false);

        Assert.Equal(File.ReadAllBytes(first.Hex), File.ReadAllBytes(second.Hex));
    }

    /// <summary>The program on the ATtiny85 too, which has no MUL and no JMP: the same bytes over its console's pin.</summary>
    [AvrSimulatorFact]
    public async Task The_third_bytes_of_sums_are_right_on_the_ATtiny85()
    {
        var assembly = AvrFixRuns.Compile(AvrArithmeticPrograms.Third5, "Third5");
        var dotnet = await HostRun.RunOnDotnetAsync(assembly, "Third5", Path.Combine(_scratch, "dotnet"));

        var run = AvrFixRuns.RunAttiny85(AvrFixRuns.BuildFor(assembly, "Third5", "attiny85", Path.Combine(_scratch, "tiny")), 2_000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(dotnet.Text, run.Text);
    }

    /// <summary>
    /// An <c>adc</c> that takes the carry of an addition on one way and the borrow of a subtraction on the other, in inline
    /// assembly, so that LLVM without its tail merging has it too: the build stops, with the function and what to do.
    /// </summary>
    [AvrFact]
    public void A_carry_that_cannot_be_told_stops_the_build()
    {
        var error = Assert.Throws<ChipSharpException>(() => UnoProgram.BuildC(_scratch, "Mixed", Runs(
            "\"cpi r22, 0\\n\\tbreq 1f\\n\\tsubi r24, 5\\n\\trjmp 2f\\n1:\\tadd r24, r22\\n2:\\tadc r24, r22\\n\\t\"")));

        Assert.Equal("LLVM's code for the AVR adds two numbers of 32 or 64 bits with the wrong carry in work ('program.c'), a fault " +
            "of its AVR code generator that ChipSharp cannot put right here. A method of its own for the sum, or its result in a " +
            "variable of its own before a part of it is used, avoids it.", error.Message);
    }

    /// <summary>
    /// A store 65 bytes from Y, which clang takes from inline assembly without a word and writes as one to Y+1.
    /// </summary>
    [AvrFact]
    public void An_instruction_the_chip_does_not_have_stops_the_build()
    {
        var error = Assert.Throws<ChipSharpException>(() => UnoProgram.BuildC(_scratch, "Missing", Runs(
            "\"std Y+65, r24\\n\\t\"")));

        Assert.Equal("LLVM's code for the AVR has an instruction in work ('program.c') that the chip does not have, 'std Y+65, r24', " +
            "a fault of its AVR code generator that ChipSharp cannot put right here. It happens in methods with many variables: the " +
            "same work in two smaller methods avoids it.", error.Message);
    }

    /// <summary>A C program whose function <c>work</c> runs <paramref name="body"/> with its arguments in r24 and r22.</summary>
    private static string Runs(string body) => $$"""
        __attribute__((noinline)) unsigned char work(unsigned char a, unsigned char b)
        {
            register unsigned char x __asm__("r24") = a;
            register unsigned char y __asm__("r22") = b;
            __asm__ volatile({{body}} : "+r"(x) : "r"(y) : "r5");
            return x;
        }

        int chipsharp_entry(void)
        {
            print_number(work(7, 9));
            return 0;
        }
        """;

    private static string Source(string name) => name switch
    {
        "Third5" => AvrArithmeticPrograms.Third5,
        "Carry2" => AvrArithmeticPrograms.Carry2,
        "Mix0" => AvrArithmeticPrograms.Mix0,
        "Mix5" => AvrArithmeticPrograms.Mix5,
        "Mix8" => AvrArithmeticPrograms.Mix8,
        "Shp191" => AvrArithmeticPrograms.Shp191,
        "Mix63" => AvrArithmeticPrograms.Mix63,
        "Mix310" => AvrArithmeticPrograms.Mix310,
        "Range" => AvrArithmeticPrograms.Range,
        "Late" => AvrArithmeticPrograms.Late,
        "Checked" => AvrArithmeticPrograms.Checked,
        _ => throw new ArgumentException($"No program '{name}'.", nameof(name)),
    };
}
