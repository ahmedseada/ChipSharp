using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Runtime.Esp32;
using ChipSharp.Runtime.Esp32s3;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Qemu;

/// <summary>
/// The samples built from C# for both boards as the Xtensa tests build them (<see cref="XtensaBuild"/>: the llvm code
/// generator for xtensa, the xtensa runtime and the chip's, the start-up, Espressif's clang), with the chip runtime's console
/// (the S3's, on UART0 and its USB port, wave 1) or one of the tests' own on UART0 (the ESP32's runtime has none yet), run
/// in Espressif's QEMU from the start-up's reset to the runtime's
/// halt: what they print is what .NET prints (samples/Name.expected.txt), the same instructions every run. QEMU loads the
/// .elf itself: the chips' RAM holds all of it.
/// </summary>
public sealed class XtensaRuntimeQemuTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>The tests' console on UART0: each byte into its FIFO, waiting while the FIFO is nearly full.</summary>
    private static GeneratedFile Uart0Console(QemuMachine machine) => new("qemu_test_console.c", $$"""
        #include <stdint.h>
        #define UART0 {{(machine == QemuMachine.Esp32s3 ? "0x60000000u" : "0x3FF40000u")}}
        void chipsharp_console_write(const char *bytes, unsigned int count)
        {
            for (unsigned int i = 0; i < count; i++)
            {
                while (((*(volatile uint32_t *)(UART0 + 0x1C) >> 16) & 0xFF) >= 120) {}
                *(volatile uint32_t *)UART0 = (uint8_t)bytes[i];
            }
        }
        """);

    [QemuTheory]
    [InlineData("esp32-devkitc", "Fibonacci")]
    [InlineData("esp32s3-devkitc", "Fibonacci")]
    [InlineData("esp32-devkitc", "Gcd")]
    [InlineData("esp32s3-devkitc", "Gcd")]
    [InlineData("esp32-devkitc", "BitOps")]
    [InlineData("esp32s3-devkitc", "BitOps")]
    public async Task A_sample_built_with_the_xtensa_runtime_prints_what_dotnet_prints_and_ends_at_its_halt(string board,
        string sample)
    {
        if (XtensaBuild.MissingEspClang.Value is { } missing)
        {
            Assert.Fail(missing);
        }

        var machine = QemuMachine.All.Single(m => m.Target == board);
        var elf = Build(machine, File.ReadAllText(Path.Combine(Samples.Folder, sample + ".cs")), sample,
            Path.Combine(_scratch, board));

        var options = XtensaQemu.OptionsFor(machine, elf);
        var runs = await Task.WhenAll(XtensaQemu.RunAsync(options), XtensaQemu.RunAsync(options));

        Assert.Equal(elf, options.Kernel);
        var expected = File.ReadAllText(Path.Combine(Samples.Folder, sample + ".expected.txt"));
        Assert.All(runs, run =>
        {
            Assert.True(run.Stop == QemuStop.Finished, run.ToString());
            Assert.Equal("chipsharp_halt", run.At!.Function);
            Assert.Equal(expected, run.Text);
        });
        Assert.Equal(runs[0].Instructions, runs[1].Instructions);
    }

    /// <summary>
    /// <paramref name="source"/> built for the board of <paramref name="machine"/> as <see cref="XtensaBuild.Build(byte[], string, string, ChipSharp.Targets.TargetDescription)"/>
    /// builds it, the console the chip runtime's, or the shared one (chipsharp_console.c, the floats' text) over
    /// <see cref="Uart0Console"/>.
    /// </summary>
    private static string Build(QemuMachine machine, string source, string name, string folder)
    {
        var assembly = CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name);
        var target = XtensaBuild.WithConsole(machine.Target);
        var module = IlToTir.Lower(WholeProgramPass.Analyze(IlAssembly.Load(assembly, name + ".dll"), target));
        target = module.UsesHeap ? target : target.WithoutHeap();
        IArchRuntime runtime = machine == QemuMachine.Esp32s3 ? new Esp32s3Runtime() : new Esp32Runtime();
        var shared = Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Shared");
        var startup = runtime.Startup(target).Files;
        // a chip runtime with a console of its own has the shared console already
        var ownConsole = startup.Any(file => file.FileName == "chipsharp_console.c");
        var code = new GeneratedCode(
        [
            .. new LlvmCodeGenerator().Generate(module, target).Files,
            .. startup,
            .. runtime.InterruptEntry(target).Files,
            .. runtime.Atomics(target).Files,
            .. ownConsole ? [] : (GeneratedFile[])[
                new GeneratedFile("chipsharp_console.c", File.ReadAllText(Path.Combine(shared, "chipsharp_console.c"))),
                .. target.HasHeap ? [] : (GeneratedFile[])[new GeneratedFile("chipsharp_float_text.c",
                    File.ReadAllText(Path.Combine(shared, "chipsharp_float_text.c")))],
                Uart0Console(machine)],
        ]);
        return new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = name }).Build(code, target).Path;
    }
}
