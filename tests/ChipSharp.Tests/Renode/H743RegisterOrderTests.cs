using ChipSharp.Runtime.ArmV7M;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Stm32h743;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// Registers.Write and Registers.Read in order with the program's memory on the Cortex-M7 (r/h743-register-dmb): the STM32H743
/// may let a write to its RAM pass one to a device, so a barrier stands before a register's write and after its read, and
/// nowhere on the chips that do not reorder. Renode does not model the reordering: its run says that the registers and the
/// RAM still read and write as they should, not that the barrier is needed.
/// </summary>
public sealed class H743RegisterOrderTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Theory]
    [InlineData("weact-h743", true)]
    [InlineData("nucleo-h743zi2", true)]
    [InlineData("bluepill", false)]
    [InlineData("blackpill-f411", false)]
    [InlineData("nrf52840-supermini", false)]
    [InlineData("rp2350-zero", false)]
    public void Only_the_Cortex_M7_boards_say_that_they_reorder_memory(string board, bool reorders)
    {
        var header = ArmV7MRuntime.ConfigHeader(Targets.Load(board));

        Assert.Equal(reorders, header.Contains("#define CHIPSHARP_ARMV7M_REORDERS_MEMORY 1\n", StringComparison.Ordinal));
        Assert.Equal(reorders, header.Contains("CHIPSHARP_ARMV7M_REORDERS_MEMORY", StringComparison.Ordinal));
    }

    /// <summary>
    /// A buffer in the AXI SRAM written and read back by its address, and the LED (PE3) set and reset through its port's
    /// registers, with a delay in between.
    /// </summary>
    private const string RegisterProgram = """
        using System;
        using ChipSharp.Hardware;

        const uint Buffer = 603_979_776, Words = 64;               // the AXI SRAM: free, as the program makes no object
        const uint PortE = 1_476_530_176, Output = PortE + 20, SetReset = PortE + 24;

        Pin.Output(67);                                            // PE3
        for (uint i = 0; i < Words; i++)
        {
            Registers.Write(Buffer + 4 * i, i * i + 7);
        }

        uint sum = 0;
        for (uint i = 0; i < Words; i++)
        {
            sum += Registers.Read(Buffer + 4 * i);
        }

        Console.WriteLine(sum);
        for (var i = 0; i < 3; i++)
        {
            Registers.Write(SetReset, 8);
            var on = Registers.Read(Output) & 8;
            Timing.DelayMilliseconds(5);
            Registers.Write(SetReset, 8u << 16);
            var off = Registers.Read(Output) & 8;
            Console.WriteLine($"{on} {off}");
        }

        Console.WriteLine("end");
        """;

    [PicoFact]
    public void A_registers_write_has_a_barrier_before_it_and_its_read_one_after_it()
    {
        var elf = Stm32h743Build.Build(RegisterProgram, "Registers", _scratch).Elf;

        Assert.Equal(["dmb sy", "str", "bx lr"], Instructions(elf, "ChipSharp_Runtime_RegisterWrite"));
        Assert.Equal(["ldr", "dmb sy", "bx lr"], Instructions(elf, "ChipSharp_Runtime_RegisterRead"));
    }

    [PicoTheory]
    [InlineData("bluepill")]
    [InlineData("blackpill-f411")]
    public async Task A_chip_that_keeps_the_order_has_no_barrier_there(string board)
    {
        var elf = await BuildAsync("""
            using System;
            using ChipSharp.Hardware;

            const uint Buffer = 536_875_008;
            Registers.Write(Buffer, 5);
            Console.WriteLine(Registers.Read(Buffer));
            """, "Registers", board);

        Assert.Equal(["str", "bx lr"], Instructions(elf, "ChipSharp_Runtime_RegisterWrite"));
        Assert.Equal(["ldr", "bx lr"], Instructions(elf, "ChipSharp_Runtime_RegisterRead"));
    }

    [RenodeFact]
    public async Task The_registers_and_the_RAM_read_back_what_the_program_wrote()
    {
        var program = Stm32h743Build.Build(RegisterProgram, "Registers", _scratch);

        var run = await RenodeRun.RunAsync(new RenodeOptions(RenodeMachine.H743, program.Elf, 1_000), Path.Combine(_scratch, "renode"));

        Assert.True(run.Stop == RenodeStop.Finished, run.ToString());
        Assert.Equal("85792\r\n8 0\r\n8 0\r\n8 0\r\nend\r\n", run.Text());
    }

    /// <summary>The page's example (docs/targets): a DMA stream that copies a buffer the program fills.</summary>
    [PicoFact]
    public async Task The_pages_example_of_a_DMA_builds() => Assert.True(File.Exists(await BuildAsync("""
        using System;
        using ChipSharp.Hardware;

        for (uint i = 0; i < Dma.Words; i++)
        {
            Registers.Write(Dma.Source + 4 * i, i * 3);
        }

        Registers.Write(Dma.ClockEnable, Registers.Read(Dma.ClockEnable) | Dma.Dma2Clock);
        Registers.Write(Dma.StreamCount, Dma.Words);
        Registers.Write(Dma.StreamFrom, Dma.Source);
        Registers.Write(Dma.StreamTo, Dma.Target);
        Registers.Write(Dma.StreamControl, Dma.MemoryToMemory | Dma.WholeWords | Dma.Enable);

        while ((Registers.Read(Dma.Status) & Dma.Complete) == 0)
        {
        }

        Console.WriteLine(Registers.Read(Dma.Target + 4 * 5));

        static class Dma
        {
            public const uint Words = 64, Source = 603_979_776, Target = Source + 1024;
            public const uint ClockEnable = 1_476_543_704, Dma2Clock = 2;
            public const uint Status = 1_073_873_920, Complete = 32;
            public const uint StreamControl = Status + 16, StreamCount = Status + 20, StreamFrom = Status + 24, StreamTo = Status + 28;
            public const uint MemoryToMemory = 128, WholeWords = 22_016, Enable = 1;
        }
        """, "Dma", "weact-h743")));

    /// <summary>The source built by chipsharp build --keep for <paramref name="board"/>: its ELF.</summary>
    private async Task<string> BuildAsync(string source, string name, string board)
    {
        Directory.CreateDirectory(_scratch);
        var dll = Path.Combine(_scratch, name + ".dll");
        await File.WriteAllBytesAsync(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name));
        var folder = Path.Combine(_scratch, board);
        var (exitCode, _, error) = await ChipSharpCli.RunAsync("build", dll, "-t", board, "-o", folder, "--no-cache", "--keep");
        Assert.True(exitCode == 0, error);
        return Path.Combine(folder, name + ".elf");
    }

    /// <summary>A function's instructions: the name alone of those that take an address, "bx lr" and "dmb sy" whole.</summary>
    private static IEnumerable<string> Instructions(string elf, string function) =>
        Stm32h743Build.Function(Stm32h743Build.Tool("llvm-objdump", "-d", "--no-show-raw-insn", elf).ReplaceLineEndings("\n"), function)
            .Split('\n').Skip(1).Select(line => line[(line.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim().Split('\t'))
            .Select(words => words[0] is "str" or "ldr" ? words[0] : string.Join(' ', words)).ToList();
}
