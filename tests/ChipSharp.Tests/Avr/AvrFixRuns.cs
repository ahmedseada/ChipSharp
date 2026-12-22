using System.Globalization;
using System.Text;
using System.Text.Json;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Build;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Image.Hex;
using ChipSharp.Image.Uf2;
using ChipSharp.Ir;
using ChipSharp.Runtime.Atmega328p;
using ChipSharp.Simulators.Avr;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// What a run of chipsim's AVR chip in this process printed, the console's bytes (USART0's on the Uno, the console pin's on
/// the ATtiny85: --usart0), and its RAM when it stopped (the data space from address 0: the registers, the I/O and the SRAM).
/// </summary>
internal sealed record AvrChipRun(int ExitCode, IReadOnlyList<string> Lines, byte[] Console, byte[] Ram)
{
    /// <summary>The console's bytes as text.</summary>
    public string Text => Encoding.UTF8.GetString(Console);

    /// <summary>The last line: why the run stopped.</summary>
    public string Stopped => Lines.LastOrDefault() ?? "";

    public override string ToString() => $"exit code {ExitCode}\n{string.Join('\n', Lines)}";
}

/// <summary>
/// Builds and runs for the tests of the AVR fixes of December 2026 (the struct fix, the lost products, Structs/Large, the
/// frame pointer): C# compiled with <see cref="AvrStructPrograms.Usings"/>, built for the Uno as <see cref="UnoBuild"/>
/// builds it but with the toolchain's options at hand (its notes, its build cache, the assembly it reads), or for another AVR
/// board as <c>chipsharp build</c> builds it; and runs in chipsim in this process, where the RAM can be read afterwards.
/// </summary>
internal static class AvrFixRuns
{
    /// <summary>The offset of the AVR's data addresses in its .elf (an ATmega's RAM is at 0x800000 there).</summary>
    public const uint DataOffset = 0x800000;

    /// <summary>
    /// <paramref name="source"/> compiled, with the usings it takes for granted; with <paramref name="hardware"/> it may use
    /// ChipSharp.Hardware.
    /// </summary>
    public static byte[] Compile(string source, string name, bool hardware = false) => hardware
        ? CSharpCompiler.Compile([source, AvrStructPrograms.Usings], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name)
        : CSharpCompiler.Compile([source, AvrStructPrograms.Usings], name);

    /// <summary>
    /// The compiled C# <paramref name="assembly"/> built for the Uno (<paramref name="target"/>, or the shipped one) into
    /// <paramref name="folder"/>, as <see cref="UnoBuild"/> builds it, the toolchain with <paramref name="useCache"/> and
    /// <paramref name="cacheFolder"/>; and the notes the toolchain gave.
    /// </summary>
    public static (AvrProgram Program, IReadOnlyList<string> Notes) BuildUno(byte[] assembly, string name, string folder,
        TargetDescription? target = null, bool useCache = true, string? cacheFolder = null)
    {
        target ??= UnoBuild.Target;
        var module = IlToTir.Lower(WholeProgramPass.Analyze(IlAssembly.Load(assembly, name + ".dll"), target));
        return Link(module, module.UsesHeap ? target : target.WithoutHeap(), name, folder, useCache, cacheFolder);
    }

    /// <summary>The TIR <paramref name="module"/> built for the Uno, without a heap, into <paramref name="folder"/>.</summary>
    public static AvrProgram BuildUno(TirModule module, string name, string folder) =>
        Link(module, UnoBuild.Target.WithoutHeap(), name, folder, useCache: true, cacheFolder: null).Program;

    /// <summary>
    /// The compiled C# <paramref name="assembly"/> (which may use ChipSharp.Hardware) built for the board
    /// <paramref name="target"/> as <c>chipsharp build</c> builds it, into <paramref name="folder"/>: the .hex, its .elf beside
    /// it.
    /// </summary>
    public static string BuildFor(byte[] assembly, string name, string target, string folder)
    {
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, assembly);
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
            KeepIntermediates = true,
        }).OutputPath;
    }

    /// <summary>
    /// A copy of the shipped target files in <paramref name="folder"/>, with "clang.lostProducts" of targets/arch/avr.json
    /// <paramref name="lostProducts"/>: the Uno loaded from there.
    /// </summary>
    public static TargetDescription UnoWithLostProducts(string folder, string lostProducts)
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "targets");
        foreach (var file in Directory.GetFiles(shipped, "*.json", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(folder, Path.GetRelativePath(shipped, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, overwrite: true);
        }

        var avr = Path.Combine(folder, "arch", "avr.json");
        var text = File.ReadAllText(avr);
        Assert.Contains("\"lostProducts\": \"repair\"", text, StringComparison.Ordinal);
        File.WriteAllText(avr, text.Replace("\"lostProducts\": \"repair\"", $"\"lostProducts\": \"{lostProducts}\"",
            StringComparison.Ordinal));
        return new TargetLoader(folder).Load("uno");
    }

    /// <summary>
    /// Runs the Uno's <paramref name="hex"/> in chipsim's ATmega328P in this process for at most <paramref name="milliseconds"/>
    /// of simulated time, with more of run.mjs's options; <paramref name="profile"/> writes where the cycles went and the
    /// stack pointer's lowest value (--profile).
    /// </summary>
    public static AvrChipRun RunUno(string hex, int milliseconds, string? profile = null)
    {
        var lines = new List<string>();
        string[] arguments =
        [
            hex, "--ms", milliseconds.ToString(CultureInfo.InvariantCulture), "--usart0", Usart(hex),
            .. profile is null ? Array.Empty<string>() : new[] { "--profile", profile },
        ];
        var options = AtmegaOptions.Parse(Atmega328pChip.Board, arguments);
        var chip = new Atmega328pChip(options, AtmegaImage.Load(hex, options.Board.Name), lines.Add);
        var exitCode = chip.Run();
        return new AvrChipRun(exitCode, lines, Console(hex), [.. chip.Ram]);
    }

    /// <summary>
    /// Runs the ATtiny85's <paramref name="hex"/> in chipsim's ATtiny85 in this process (the chip on its own, at 8 MHz).
    /// </summary>
    public static AvrChipRun RunAttiny85(string hex, int milliseconds)
    {
        var lines = new List<string>();
        var options = Attiny85Options.Parse(
            [hex, "--ms", milliseconds.ToString(CultureInfo.InvariantCulture), "--usart0", Usart(hex)]);
        var chip = new Attiny85Chip(options, Attiny85Image.Load(hex), lines.Add);
        var exitCode = chip.Run();
        return new AvrChipRun(exitCode, lines, Console(hex), [.. chip.Ram]);
    }

    /// <summary>The stack pointer's lowest value in a run, from the profile chipsim wrote (--profile).</summary>
    public static long LowestStackPointer(string profile)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(profile));
        return json.RootElement.GetProperty("minStackPointer").GetInt64();
    }

    /// <summary>The data address of the symbol <paramref name="name"/> of the .elf at <paramref name="elf"/>.</summary>
    public static int DataAddress(string elf, string name) => (int)(ElfFile.Read(elf).Symbols[name] - DataOffset);

    /// <summary>The bytes of the USART0's file of a run (the console's bytes) as text.</summary>
    public static string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes);

    /// <summary>Where a run of <paramref name="hex"/> writes the console's bytes.</summary>
    private static string Usart(string hex) => Path.ChangeExtension(hex, ".usart0.bin");

    /// <summary>The console's bytes of the run of <paramref name="hex"/>; none when it wrote none.</summary>
    private static byte[] Console(string hex) => File.Exists(Usart(hex)) ? File.ReadAllBytes(Usart(hex)) : [];

    private static (AvrProgram Program, IReadOnlyList<string> Notes) Link(TirModule module, TargetDescription target, string name,
        string folder, bool useCache, string? cacheFolder)
    {
        IArchRuntime runtime = new Atmega328pRuntime();
        var code = new GeneratedCode(
        [
            .. new LlvmCodeGenerator().Generate(module, target).Files,
            .. runtime.Startup(target).Files,
            .. runtime.InterruptEntry(target).Files,
            .. runtime.Atomics(target).Files,
        ]);
        var binary = new ClangToolchain(new ClangToolchainOptions
        {
            Driver = ClangDriver.Zig, OutputFolder = folder, ProgramName = name, UseCache = useCache, CacheFolder = cacheFolder,
        }).Build(code, target);

        var hex = Path.ChangeExtension(binary.Path, ".hex");
        using (var output = File.Create(hex))
        {
            new IntelHexImageFormat().Package(binary, target, output);
        }

        return (new AvrProgram(binary.Path, hex, MemoryReport.Read(binary, target)), binary.Notes);
    }
}
