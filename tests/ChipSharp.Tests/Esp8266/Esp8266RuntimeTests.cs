using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Frontend;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Esp8266;
using ChipSharp.Runtime.Xtensa;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Esp8266;

/// <summary>
/// The ESP8266's runtime (src/ChipSharp.Runtime.Esp8266, on the xtensa-call0 runtime) as <c>chipsharp build</c> takes it
/// for the D1 Mini: every function of the hardware contract its target has, defined with the contract's types (the C
/// includes the header); the reset handler, the vectors and the exception entry in IRAM, where the ROM loads them, and the
/// rest in the flash; the helpers a core without DIV32, MUL32_HIGH and FPU calls, linked only when a program divides or
/// multiplies longs; the call0 ABI throughout (no ENTRY, RETW or windowed call). With Espressif's LLVM; what the runtime does
/// when it runs is the chipsim and QEMU tests'.
/// </summary>
public sealed class Esp8266RuntimeTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void Each_C_file_that_defines_a_function_of_the_contract_includes_its_header()
    {
        var target = Targets.Load("d1-mini");
        var files = RuntimeFiles(target);

        Assert.Single(files, f => f.FileName == HardwareContract.HeaderFileName);
        // the chip's and the call0 runtime's own C files that define a function of the contract (its name, its
        // parameters, then a body)
        var defining = files.Where(f => f.FileName.EndsWith(".c", StringComparison.Ordinal)
            && (f.FileName.StartsWith("esp8266_", StringComparison.Ordinal) || f.FileName.StartsWith("xtensa_call0_", StringComparison.Ordinal))
            && HardwareContract.Functions.Any(function => System.Text.RegularExpressions.Regex.IsMatch(f.Content,
                $@"\b{function.Name}\s*\([^;{{]*\)\s*\{{"))).ToList();
        Assert.NotEmpty(defining);
        Assert.All(defining, file => Assert.Contains($"#include \"{HardwareContract.HeaderFileName}\"", file.Content));
        // the call0 runtime, not the windowed one: its reset handler and vectors, the dispatch for the LX106's 15 interrupts
        Assert.Contains(files, f => f.FileName == XtensaCall0Runtime.StartupFileName);
        Assert.DoesNotContain(files, f => f.FileName == XtensaRuntime.StartupFileName || f.FileName == XtensaRuntime.VectorsFileName);
        var dispatch = Assert.Single(files, f => f.FileName == XtensaRuntime.DispatchFileName).Content;
        Assert.Contains("chipsharp_isr_irq14,\n};", dispatch);
        Assert.Contains("pending &= enabled & 0x00003fffu;", dispatch);
    }

    [XtensaFact]
    public void The_runtime_defines_every_function_its_target_has_with_the_contracts_types()
    {
        var target = Targets.Load("d1-mini");
        var names = Referenced(target);
        var program = new StringBuilder()
            .Append("#include \"").Append(HardwareContract.HeaderFileName).Append("\"\n\n")
            .Append(string.Concat(Interrupts.ForTarget(target).Values.Where(i => i.Clear is not null).Select(i => $"void {i.Clear}(void);\n")))
            .Append("typedef void (*function)(void);\n\nstatic volatile function const used[] =\n{\n")
            .Append(string.Concat(names.Select(name => $"    (function){name},\n")))
            .Append("};\n\nchipsharp_i32 chipsharp_entry(void)\n{\n    chipsharp_i32 count = 0;\n")
            .Append("    for (unsigned int i = 0; i < sizeof used / sizeof used[0]; i++)\n    {\n")
            .Append("        count += used[i] != 0;\n    }\n\n    return count;\n}\n")
            .ToString();
        // a program that calls ConsolePort's functions has the runtime's sign of it (ConsolePortRuntime)
        var code = new GeneratedCode([.. RuntimeFiles(target), .. ConsolePortRuntime.Files, new GeneratedFile("contract.c", program)]);

        var elf = new ClangToolchain(new ClangToolchainOptions { OutputFolder = _scratch, ProgramName = "Contract", UseCache = false })
            .Build(code, target).Path;

        var symbols = ElfFile.Read(elf).Symbols;
        Assert.All(names, name => Assert.True(symbols.ContainsKey(name), $"{name} is not in the program"));
    }

    [XtensaFact]
    public void The_reset_handler_and_vectors_are_in_IRAM_and_the_program_in_the_flash_with_the_call0_ABI()
    {
        var elfPath = Build("Blink", "Pin.Output(2);\nwhile (true)\n{\n    Pin.Toggle(2);\n    Timing.DelayMilliseconds(500);\n}");
        var elf = ElfFile.Read(elfPath);
        var symbols = elf.Symbols;

        Assert.Equal(symbols["chipsharp_reset"], elf.Entry);
        Assert.InRange(elf.Entry, 0x40100000u, 0x40107FFFu);
        Assert.Equal(0x40100000u, symbols["chipsharp_vectors"]);
        Assert.InRange(symbols["chipsharp_chip_boot"], 0x40100000u, 0x40107FFFu);
        Assert.InRange(symbols["chipsharp_user_exception"], 0x40100000u, 0x40107FFFu);
        Assert.InRange(symbols["chipsharp_start"], 0x40210000u, 0x402FFFFFu);
        Assert.InRange(symbols["chipsharp_entry"], 0x40210000u, 0x402FFFFFu);
        Assert.InRange(symbols["chipsharp_isr_irq6"], 0x40210000u, 0x402FFFFFu);
        // a blink divides and multiplies nothing 64-bit: none of the helpers; and no heap
        Assert.False(symbols.ContainsKey("__divsi3"));
        Assert.False(symbols.ContainsKey("chipsharp_heap_memory"));

        var code = XtensaBuild.Tool("llvm-objdump", "-d", "--mcpu=esp8266", elfPath);
        foreach (var windowed in (string[])["\tentry\t", "\tretw", "\tcall4\t", "\tcall8\t", "\tcall12\t", "\tcallx8\t", "\tmovsp\t"])
        {
            Assert.DoesNotContain(windowed, code);
        }

        Assert.Contains("\tcallx0\t", code);
    }

    [XtensaFact]
    public void A_division_links_the_32_bit_helpers_and_a_long_product_the_64_bit_one()
    {
        var elf = Build("Divide", """
            var seed = (int)Environment.TickCount64 + 7;
            long big = seed;
            Console.WriteLine(seed / 3 + seed % 5 + (int)((uint)seed / 7u) + (int)(big * big >> 3));
            """);
        var symbols = ElfFile.Read(elf).Symbols;

        Assert.Contains("__divsi3", symbols.Keys);
        Assert.Contains("__modsi3", symbols.Keys);
        Assert.Contains("__udivsi3", symbols.Keys);
        Assert.Contains("__muldi3", symbols.Keys);
    }

    /// <summary>A program of <paramref name="statements"/> built for the D1 Mini as chipsharp build builds it; its .elf.</summary>
    private string Build(string name, string statements)
    {
        var source = "using System;\nusing ChipSharp.Hardware;\n\n" + statements;
        var dll = Path.Combine(_scratch, name + ".dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "d1-mini",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, name),
            KeepIntermediates = true,
        });
        return Path.Combine(_scratch, name, name + ".elf");
    }

    /// <summary>The functions of the contract <paramref name="target"/> has, and the clear functions of its events.</summary>
    private static List<string> Referenced(TargetDescription target) =>
    [
        .. HardwareContract.For(target).Select(f => f.Name),
        .. Interrupts.ForTarget(target).Values.Select(i => i.Clear).OfType<string>(),
    ];

    private static List<GeneratedFile> RuntimeFiles(TargetDescription target)
    {
        var runtime = new Esp8266Runtime();
        // and a program that uses Storage has the storage area's file, one that uses the serial line control its part
        return [.. runtime.Startup(target).Files, .. runtime.InterruptEntry(target).Files, .. runtime.Atomics(target).Files,
            .. runtime.Storage(target).Files, .. Contract.ContractParts.Files(runtime, target)];
    }
}
