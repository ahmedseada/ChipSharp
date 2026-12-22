using ChipSharp.Simulators;
using ChipSharp.Simulators.Pdk14;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// chipsim's --stack on the Padauk chips (<see cref="PdkStackMeter"/>): at the end of a run, just before the "stopped"
/// line and at its time, how deep the program's stack went, from where it first set SP, at worst with the interrupt on
/// top of the deepest Main went with interrupts on, against the chip's RAM. On a PFS154 program of a few words written
/// here (the examples' own figures are <see cref="Padauk.PadaukCoreRunTests"/>'s); refused on a chip of another family.
/// </summary>
public sealed class ChipsimStackTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public ChipsimStackTests() => Directory.CreateDirectory(_scratch);

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>
    /// A PFS154 program: goto 0x20; at the interrupt's 0x10, pushaf, INTRQ cleared, popaf, reti; at 0x20, IHRC / 8, SP
    /// 0x0c, PA0's interrupt on (INTEN bit 0), engint, then a call to a stopexe that sleeps there for good (SP 0x0e), each
    /// wake going back to sleep: when nothing is left to wake it, the program has finished.
    /// </summary>
    private string Sleeper()
    {
        var core = PdkCore.Pdk14;
        var words = new Dictionary<int, ushort>();
        void At(int address, params (PdkOp Op, int Operand)[] program)
        {
            for (var i = 0; i < program.Length; i++)
            {
                words[address + i] = core.Encode(program[i].Op, program[i].Operand);
            }
        }

        At(0x00, (PdkOp.Goto, 0x20));
        At(0x10, (PdkOp.Pushaf, 0), (PdkOp.MovAK, 0), (PdkOp.MovIoA, 0x05), (PdkOp.Popaf, 0), (PdkOp.Reti, 0));
        At(0x20, (PdkOp.MovAK, 0x3C), (PdkOp.MovIoA, 0x03), (PdkOp.MovAK, 0x0C), (PdkOp.MovIoA, Pdk14Cpu.SpAddress),
            (PdkOp.MovAK, 0x01), (PdkOp.MovIoA, 0x04), (PdkOp.MovAK, 0x00), (PdkOp.MovIoA, 0x05), (PdkOp.Engint, 0),
            (PdkOp.Call, 0x2B), (PdkOp.Goto, 0x2A), (PdkOp.Stopexe, 0), (PdkOp.Goto, 0x2B));
        var path = Path.Combine(_scratch, "sleeper.ihx");
        File.WriteAllLines(path,
        [
            .. words.OrderBy(word => word.Key).Select(word =>
            {
                byte[] record = [2, (byte)(2 * word.Key >> 8), (byte)(2 * word.Key), 0, (byte)word.Value, (byte)(word.Value >> 8)];
                return ":" + Convert.ToHexString([.. record, (byte)-record.Sum(b => b)]);
            }),
            ":00000001FF",
        ]);
        return path;
    }

    [Fact]
    public void Stack_says_how_deep_Main_and_the_interrupt_on_top_of_it_went_just_before_the_stopped_line()
    {
        var run = Simulation.Run(SimulationOptions.Parse("pfs154", [Sleeper(), "--ms", "10", "--input", "PA0=high@1ms", "--stack"]));

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.StartsWith("stopped: the program has finished", run.Stopped, StringComparison.Ordinal);
        Assert.Equal(run.Lines[^1][..15], run.Lines[^2][..15]);
        Assert.True("stack: 6 bytes at its deepest (SP 0x0c to 0x12), 6 at worst (4 for the interrupt on 0x0e, the deepest with " +
            "interrupts on), 110 of 128 bytes of RAM left at worst; 1 interrupt" == run.Lines[^2][16..], run.Output);
        var stack = Assert.IsType<Pdk14Chip>(run.Chip).Stack;
        Assert.Equal((0x0c, 0x12, 0x0e, 4, 0x12, 6, 6, 1), (stack.Start, stack.Deepest, stack.DeepestWithInterruptsOn,
            stack.DeepestInterrupt, stack.WorstCase, stack.DeepestBytes, stack.WorstCaseBytes, stack.Interrupts));
    }

    [Fact]
    public void Stack_without_an_interrupt_says_so()
    {
        var run = Simulation.Run(SimulationOptions.Parse("pfs154", [Sleeper(), "--ms", "10", "--stack"]));

        Assert.Equal("stack: 2 bytes at its deepest (SP 0x0c to 0x0e), 114 of 128 bytes of RAM left; no interrupt came",
            run.Lines[^2][16..]);
    }

    [Fact]
    public void Stack_before_the_program_set_SP_says_it_never_did()
    {
        var run = Simulation.Run(SimulationOptions.Parse("pfs154", [Sleeper(), "--ms", "0.01", "--stack"]));

        Assert.Equal("stack: the program never set SP (the deepest SP 0x00), 128 bytes of RAM", run.Lines[^2][16..]);
        var stack = Assert.IsType<Pdk14Chip>(run.Chip).Stack;
        Assert.Equal(((int?)null, (int?)null, (int?)null), (stack.Start, stack.DeepestBytes, stack.WorstCaseBytes));
    }

    [Fact]
    public void Without_stack_there_is_no_stack_line()
    {
        var run = Simulation.Run(SimulationOptions.Parse("pfs154", [Sleeper(), "--ms", "10"]));

        Assert.DoesNotContain(run.Lines, line => line.Contains("] stack: ", StringComparison.Ordinal));
        Assert.False(SimulationOptions.Parse("pfs154", [Sleeper()]).Stack);
        Assert.True(SimulationOptions.Parse("pfs154", [Sleeper(), "--stack"]).Stack);
    }

    [Fact]
    public void Stack_is_for_the_Padauk_chips_and_the_usage_names_it_and_the_new_chips()
    {
        var stm8 = Path.Combine(_scratch, "halt.ihx");
        File.WriteAllText(stm8, ":048000008200800476\n:018004008EED\n:00000001FF\n"); // the reset vector to 0x8004; halt
        using var printed = new StringWriter();
        using var errors = new StringWriter();

        var exitCode = Simulation.Command(["stm8s103", stm8, "--stack"], printed, errors);

        Assert.Equal(2, exitCode);
        Assert.Contains("chipsim: --stack is for the Padauk chips, not the STM8S103.", printed + errors.ToString(),
            StringComparison.Ordinal);
        Assert.Contains("|pms150c|pms150g|pfs173|", Simulation.Usage, StringComparison.Ordinal);
        Assert.Contains("[--stack]", Simulation.Usage, StringComparison.Ordinal);
    }
}
