using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Tests.Llvm;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Tir;
using static ChipSharp.Tests.Llvm.LlvmSamples;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The AVR struct fix (dc5afaa4, merged as da4c4495: "big structs on the AVR go by address"). LLVM 22.1.8's AVR backend
/// stores a byte of a call's stack arguments past STD's 6-bit reach (std Y+65 is Y+1 in the machine code) and loses bytes of
/// a value of many registers, so on an AVR a struct of 32 bytes or more is bytes in memory (LlvmMemoryValues), passed by
/// the address of the caller's copy and returned where the caller says, and a call with more than 63 bytes of arguments on
/// the stack passes them in one struct by its address (LlvmAvrCalls.TakesBlock). The .ll says so; the programs that were
/// wrong print what .NET prints on the Uno, the Pro Micro and the ATtiny85; and no displacement past 63 is left in the
/// assembly.
/// </summary>
public sealed class AvrBigStructTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// 31 bytes are 31 registers to LLVM, and stay a value; 32, as many as the chip has, are no value of LLVM's on an AVR:
    /// a parameter is the address of the caller's copy, which the function only reads (noalias), and a result is written
    /// where a hidden first argument says. The Pico's structs of 32 bytes stay values.
    /// </summary>
    [Fact]
    public void A_struct_of_31_bytes_stays_a_value_and_one_of_32_goes_by_its_address_on_an_avr_only()
    {
        const string Program = """
            using System;
            using System.Runtime.CompilerServices;

            Console.WriteLine(P.Take31(P.Make31(3)) + P.Take32(P.Make32(5)));

            static class P
            {
                public static S31 Make31(int k) { S31 r = default; r[k] = (byte)k; return r; }
                public static S32 Make32(int k) { S32 r = default; r[k] = (byte)k; return r; }
                public static int Take31(S31 x) => x[3] + x[30];
                public static int Take32(S32 x) => x[5] + x[31];
            }

            [InlineArray(31)] struct S31 { byte e; }
            [InlineArray(32)] struct S32 { byte e; }
            """;

        var uno = Ll(Program, UnoBuild.Target);
        var pico = Ll(Program, LlvmTargets.Pico);

        Assert.Contains("define internal %struct.S31 @P_Make31(i32 %p.k) ", uno, StringComparison.Ordinal);
        Assert.Contains("define internal i32 @P_Take31(%struct.S31 %p.x) ", uno, StringComparison.Ordinal);
        Assert.Contains("define internal void @P_Make32(ptr noalias %result, i32 %p.k) ", uno, StringComparison.Ordinal);
        Assert.Contains("define internal i32 @P_Take32(ptr noalias readonly captures(none) %p.x) ", uno, StringComparison.Ordinal);
        Assert.Contains("define internal %struct.S32 @P_Make32(i32 %p.k) ", pico, StringComparison.Ordinal);
        Assert.Contains("define internal i32 @P_Take32(%struct.S32 %p.x) ", pico, StringComparison.Ordinal);
        Assert.DoesNotContain("noalias", pico, StringComparison.Ordinal);
    }

    /// <summary>
    /// Bytes as arguments, each rounded up to 2: the first 9 go in r25 down to r8, the rest on the stack. 62 bytes there
    /// are passed as before, each argument as it is; 64, more than STD reaches, are one struct the caller fills, passed by
    /// its address, which the function reads its parameters from first. A function of the runtime's C (external) has its
    /// own convention and is always called as it is, with the byte of stack that sets its calls up in the prologue. The
    /// Pico takes 41 bytes as they are.
    /// </summary>
    [Fact]
    public void A_call_with_more_than_63_bytes_on_the_stack_passes_one_address_but_a_call_of_the_runtimes_never_does()
    {
        var bytes40 = string.Join(", ", Enumerable.Range(1, 40).Select(i => "byte a" + i.ToString(CultureInfo.InvariantCulture)));
        var values40 = string.Join(", ", Enumerable.Range(1, 40).Select(i => i.ToString(CultureInfo.InvariantCulture)));
        var program = $$"""
            using System;

            Console.WriteLine(P.Args62({{values40}}) + P.Args64({{values40}}, 41));

            static class P
            {
                public static int Args62({{bytes40}}) => a1 + a40 * 3 + a39;
                public static int Args64({{bytes40}}, byte a41) => a1 + a41 * 3 + a39;
            }
            """;

        var uno = Ll(program, UnoBuild.Target);
        var pico = Ll(program, LlvmTargets.Pico);

        var block = "{ " + string.Join(", ", Enumerable.Repeat("i8", 41)) + " }";
        Assert.Contains("define internal i32 @P_Args62(i8 %p.a1, i8 %p.a2, ", uno, StringComparison.Ordinal);
        Assert.Matches(@"call i32 @P_Args62\(i8 1, i8 2, [^\n]*, i8 40\)", uno);
        Assert.Contains("define internal i32 @P_Args64(ptr %arguments) ", uno, StringComparison.Ordinal);
        Assert.Contains($"  %call.arguments = alloca {block}, align 1\n", uno, StringComparison.Ordinal);
        Assert.Contains("call i32 @P_Args64(ptr %call.arguments)", uno, StringComparison.Ordinal);
        Assert.Contains($"  %p.a41 = load i8, ptr ", Define(uno, "P_Args64"), StringComparison.Ordinal);
        Assert.Contains("define internal i32 @P_Args64(i8 %p.a1, i8 %p.a2, ", pico, StringComparison.Ordinal);
        Assert.DoesNotContain("call.arguments", pico, StringComparison.Ordinal);

        var module = TirSamples.WithMain(new TirModule("Demo"));
        var sink = module.AddExternalFunction("Program.Sink", TirType.I32,
            [.. Enumerable.Range(0, 41).Select(i => ("p" + i.ToString(CultureInfo.InvariantCulture), TirType.I8))]);
        var caller = module.AddFunction("Program.Caller", TirType.I32);
        var b = new TirBuilder(caller.AddBlock("entry"));
        b.Return(b.Call(sink, [.. Enumerable.Range(0, 41).Select(i => (TirValue)b.Const(TirType.I8, i))]));

        var external = Define(Assert.Single(new LlvmCodeGenerator().Generate(module, AvrCode.Uno()).Files).Content,
            "Program_Caller");

        Assert.Matches(@"call i32 @Program_Sink\(i8 0, i8 1, [^\n]*, i8 40\)", external);
        Assert.Contains("  %avr.frame = alloca i8, align 1\n", external, StringComparison.Ordinal);
        Assert.DoesNotContain("call.arguments", external, StringComparison.Ordinal);
    }

    /// <summary>
    /// A load of a struct in memory is a snapshot (TIR's load). Taken by the store right after it, the bytes go straight
    /// there, with memmove, as the two may be the same bytes; with a write in between, the load copies them into a place of
    /// the frame there and then, and the store copies from that place. On the Pico the struct is a value of LLVM's.
    /// </summary>
    [Fact]
    public void A_load_its_store_takes_next_is_one_memmove_and_a_write_between_makes_a_copy_at_the_load()
    {
        var module = TirSamples.WithMain(new TirModule("Demo"));
        var big = new TirStructType("Program.Big", ("e", new TirArrayType(TirType.I8, 40)));
        foreach (var (name, writes) in new[] { ("Direct", false), ("Changed", true) })
        {
            var function = module.AddFunction("Program." + name, TirType.Void, ("to", TirType.Ptr), ("from", TirType.Ptr));
            var b = new TirBuilder(function.AddBlock("entry"));
            var value = b.Load(big, function.Parameters[1]);
            if (writes)
            {
                b.Store(b.ElementAddress(b.FieldAddress(function.Parameters[1], big, 0), TirType.I8, b.Const(TirType.I32, 0)),
                    b.Const(TirType.I8, 1));
            }

            b.Store(function.Parameters[0], value);
            b.Return();
        }

        var uno = Assert.Single(new LlvmCodeGenerator().Generate(module, AvrCode.Uno()).Files).Content;
        var pico = Assert.Single(new LlvmCodeGenerator().Generate(module, LlvmTargets.Pico).Files).Content;

        var direct = Define(uno, "Program_Direct");
        Assert.Single(Regex.Matches(direct, @"call void @llvm\.mem(cpy|move)\."));
        Assert.Contains("call void @llvm.memmove.p0.p0.i16(ptr align 1 %p.to, ptr align 1 %p.from, i16 40, i1 false)", direct,
            StringComparison.Ordinal);
        Assert.DoesNotContain(" = alloca ", direct, StringComparison.Ordinal);

        var changed = Define(uno, "Program_Changed");
        Assert.Contains("  %value = alloca %struct.Program_Big, align 1\n", changed, StringComparison.Ordinal);
        var atLoad = changed.IndexOf("(ptr align 1 %value, ptr align 1 %p.from, i16 40, i1 false)", StringComparison.Ordinal);
        var write = changed.IndexOf("store i8 1, ptr ", StringComparison.Ordinal);
        var atStore = changed.IndexOf("(ptr align 1 %p.to, ptr align 1 %value, i16 40, i1 false)", StringComparison.Ordinal);
        Assert.True(atLoad > 0 && atLoad < write && write < atStore, changed);
        Assert.Equal(2, Regex.Matches(changed, @"call void @llvm\.mem(cpy|move)\.").Count);

        Assert.Contains("load %struct.Program_Big, ptr %p.from", Define(pico, "Program_Direct"), StringComparison.Ordinal);
        Assert.DoesNotContain("llvm.mem", Define(pico, "Program_Direct"), StringComparison.Ordinal);
    }

    /// <summary>
    /// The fix's own programs on the Uno: a struct of 96 bytes made, passed, changed and returned (-2034634218 for .NET's
    /// 707343215 before), and the reviewer's, four of whose seven lines were wrong.
    /// </summary>
    [AvrSimulatorTheory]
    [InlineData("Reduced96")]
    [InlineData("ReviewerCheck")]
    public async Task The_fixs_programs_print_over_USART0_what_dotnet_prints(string name)
    {
        await PrintsWhatDotnetPrints(name,
            name == "ReviewerCheck" ? AvrStructPrograms.ReviewerCheck : AvrStructPrograms.Reduced(96));
    }

    /// <summary>
    /// Calls with more than 63 bytes of arguments (13 longs, 12 doubles, 45 bytes; spans and small structs) and calls that
    /// take, change and return structs of each size, from 16 bytes (values of LLVM's) to 96, both sides of 32 and of 64.
    /// </summary>
    [AvrSimulatorTheory]
    [InlineData(16)]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(40)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(96)]
    public async Task Calls_with_many_arguments_and_structs_of_each_size_print_what_dotnet_prints(int size)
    {
        await PrintsWhatDotnetPrints("Arguments" + size.ToString(CultureInfo.InvariantCulture),
            AvrStructPrograms.Arguments(size));
    }

    public static TheoryData<int, int> SnapshotParts
    {
        get
        {
            var parts = new TheoryData<int, int>();
            foreach (var size in new[] { 40, 96 })
            {
                for (var part = 1; part <= 8; part++)
                {
                    parts.Add(part, size);
                }
            }

            return parts;
        }
    }

    /// <summary>
    /// Copies that must be snapshots, each of the eight parts on its own (see <see cref="AvrStructPrograms.Snapshots"/>):
    /// a struct changed after it was copied, passed to a callee that changes it through a ref, copied onto itself, between
    /// overlapping bytes, through a static field and from flash, in loops.
    /// </summary>
    [AvrSimulatorTheory]
    [MemberData(nameof(SnapshotParts))]
    public async Task Copies_that_must_be_snapshots_print_what_dotnet_prints(int part, int size)
    {
        await PrintsWhatDotnetPrints($"Snapshots{part}x{size}", AvrStructPrograms.Snapshots(size, part));
    }

    /// <summary>
    /// Calls through addresses know only the types: structs of 32 bytes and more, and 45 numbers, which take more than 63
    /// bytes, are passed as the functions they reach take them, whichever the program picks as it runs.
    /// </summary>
    [AvrSimulatorTheory]
    [InlineData(32)]
    [InlineData(40)]
    [InlineData(96)]
    public async Task Calls_through_addresses_pass_structs_and_45_numbers_as_the_functions_take_them(int size)
    {
        var (module, expected) = AvrStructPrograms.CallsThroughAddresses(size);
        var name = "Indirect" + size.ToString(CultureInfo.InvariantCulture);
        var ll = Assert.Single(new LlvmCodeGenerator().Generate(module, UnoBuild.Target.WithoutHeap()).Files).Content;
        Assert.Contains("%call.arguments", ll, StringComparison.Ordinal);
        var program = AvrFixRuns.BuildUno(module, name, Path.Combine(_scratch, name));

        var run = await AvrSimulator.RunAsync(program.Hex, 10_000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("the program has finished", run.Stopped);
        Assert.Equal(string.Concat(expected.Select(value => value.ToString(CultureInfo.InvariantCulture) + "\r\n")),
            AvrFixRuns.Text(run.Usart0));
    }

    /// <summary>The struct of 96 bytes on the Pro Micro, whose console is its USB port, once the PC has opened it.</summary>
    [AvrSimulatorFact]
    public async Task On_the_Pro_Micro_a_struct_of_96_bytes_passed_changed_and_returned_prints_what_dotnet_prints()
    {
        var dotnet = await HostRun.RunOnDotnetAsync(AvrFixRuns.Compile(AvrStructPrograms.Reduced(96), "Reduced96"), "Reduced96",
            Path.Combine(_scratch, "dotnet"));
        var assembly = AvrFixRuns.Compile(AvrStructPrograms.Reduced(96, waitForUsb: true), "ReducedUsb", hardware: true);
        var hex = AvrFixRuns.BuildFor(assembly, "ReducedUsb", "promicro", Path.Combine(_scratch, "promicro"));

        var run = await ProMicroSimulatorTests.RunAsync(hex, 1000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(dotnet.Text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n'), ProMicroSimulatorTests.ConsoleLines(run));
        Assert.Empty(run.After("USB error"));
    }

    /// <summary>A struct of 72 bytes on the ATtiny85 (512 bytes of RAM), its console a pin read as text.</summary>
    [AvrSimulatorFact]
    public async Task On_the_ATtiny85_a_struct_of_72_bytes_passed_changed_and_returned_prints_what_dotnet_prints()
    {
        var assembly = AvrFixRuns.Compile(AvrStructPrograms.Reduced(72), "Reduced72", hardware: true);
        var dotnet = await HostRun.RunOnDotnetAsync(AvrFixRuns.Compile(AvrStructPrograms.Reduced(72), "Reduced72"), "Reduced72",
            Path.Combine(_scratch, "dotnet"));
        var hex = AvrFixRuns.BuildFor(assembly, "Reduced72", "attiny85", Path.Combine(_scratch, "attiny85"));

        var run = await AvrSimulator.RunAsync(hex, 1000, "--chip", "attiny85");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.EndsWith("the program has finished: the CPU sleeps with interrupts off, so nothing can wake it", run.Stopped);
        Assert.Equal(dotnet.Text, AvrFixRuns.Text(run.Usart0));
        Assert.Empty(run.After("CONSOLE error"));
    }

    /// <summary>
    /// The assembly LLVM made of the program (the toolchain reads it for the lost products, so it is beside the object): no
    /// std or ldd with a displacement past 63, which STD's and LDD's 6 bits do not reach (badstd.mjs of the fix), in programs
    /// that pass structs of 96 bytes and 104 bytes of numbers.
    /// </summary>
    [AvrTheory]
    [InlineData("Reduced96")]
    [InlineData("Arguments96")]
    [InlineData("Snapshots96")]
    public void No_std_or_ldd_in_the_programs_assembly_reaches_past_63(string name)
    {
        var source = name switch
        {
            "Reduced96" => AvrStructPrograms.Reduced(96),
            "Arguments96" => AvrStructPrograms.Arguments(96),
            _ => AvrStructPrograms.Snapshots(96, 0),
        };
        var folder = Path.Combine(_scratch, name);
        AvrFixRuns.BuildUno(AvrFixRuns.Compile(source, name), name, folder, useCache: false);

        var assembly = File.ReadAllText(Path.Combine(folder, name + ".ll.o.s"));

        var accesses = Regex.Matches(assembly, @"^\s*(std|ldd)\s+[^\n;]*?\b([YZ])\+(\d+)", RegexOptions.Multiline);
        Assert.NotEmpty(accesses);
        Assert.Empty(accesses.Where(access => int.Parse(access.Groups[3].Value, CultureInfo.InvariantCulture) > 63)
            .Select(access => access.Value.Trim()));
    }

    /// <summary>Runs <paramref name="source"/> on .NET and on the simulated Uno: the same bytes over USART0.</summary>
    private async Task PrintsWhatDotnetPrints(string name, string source)
    {
        var assembly = AvrFixRuns.Compile(source, name);
        var dotnet = await HostRun.RunOnDotnetAsync(assembly, name, Path.Combine(_scratch, "dotnet"));
        var program = UnoBuild.Build(assembly, name, Path.Combine(_scratch, "uno"));

        var run = await AvrSimulator.RunAsync(program.Hex, 120_000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("the program has finished", run.Stopped);
        Assert.Equal(dotnet.Text, AvrFixRuns.Text(run.Usart0));
    }

    /// <summary>The .ll of the C# <paramref name="source"/> for <paramref name="target"/>, without a heap.</summary>
    internal static string Ll(string source, TargetDescription target)
    {
        var assembly = IlAssembly.Load(AvrFixRuns.Compile(source, "Test"), "Test.dll");
        var module = IlToTir.Lower(WholeProgramPass.Analyze(assembly, target));
        return string.Join('\n', new LlvmCodeGenerator().Generate(module, module.UsesHeap ? target : target.WithoutHeap()).Files
            .Where(file => file.FileName.EndsWith(".ll", StringComparison.Ordinal)).Select(file => file.Content));
    }
}
