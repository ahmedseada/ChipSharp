using System.Text;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Support;

// a ChipTheory's cases, one per chip, are its discoverer's (ChipTheoryDiscoverer), not a data attribute's
#pragma warning disable xUnit1003

namespace ChipSharp.Tests.Conformance;

/// <summary>
/// The stack-buffers wave's programs on every chip with a console, in its simulator (chipsim, avr8js, rp2040js, rp2350js,
/// Renode, Espressif's QEMU for the console cases), built as chipsharp build builds them: collection expressions into
/// spans, params spans, [InlineArray] structs and ChipSharp.Hardware's buffers print what .NET prints
/// (<see cref="StackBufferPrograms.Mixed"/>), and a struct seen as bytes does too, but on the big-endian STM8, where its
/// third byte is the temperature's high byte (<see cref="StackBufferPrograms.Payloads"/>). The PC's runs are
/// StackBufferProgramTests'.
/// </summary>
public sealed class StackBufferConformanceTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [ChipTheory("console")]
    public async Task Collection_expressions_params_spans_inline_arrays_and_the_buffers_print_what_dotnet_prints(string target)
    {
        var chip = ChipSimulators.Get(target);

        var text = await RunAsync(chip, StackBufferPrograms.Mixed, "Mixed");

        if (text is not null)
        {
            Assert.Equal(StackBufferPrograms.MixedPrinted, text);
        }
    }

    [ChipTheory("console")]
    public async Task A_struct_seen_as_bytes_through_MemoryMarshal_prints_what_dotnet_prints_in_the_chips_byte_order(string target)
    {
        var chip = ChipSimulators.Get(target);

        var text = await RunAsync(chip, StackBufferPrograms.Payloads, "Payloads");

        // the STM8 is big-endian: the temperature's (-5, 0xFFFB) bytes are FF FB there, FB FF elsewhere
        if (text is not null)
        {
            Assert.Equal(chip.Target == "stm8s103-board"
                ? StackBufferPrograms.PayloadsPrinted.Replace("\r\n251\r\n", "\r\n255\r\n", StringComparison.Ordinal)
                : StackBufferPrograms.PayloadsPrinted, text);
        }
    }

    /// <summary>
    /// <paramref name="source"/> built for <paramref name="chip"/> and run to its end: what its console printed; null on the
    /// PFS154, whose 128 bytes of RAM and 2 K words of program memory the program does not fit (the build says so).
    /// </summary>
    private async Task<string?> RunAsync(ChipSimulator chip, string source, string name)
    {
        if (chip.Target == "pfs154-bare")
        {
            var error = Assert.Throws<ChipSharp.Abstractions.ChipSharpException>(() =>
                chip.Build(source, name, Path.Combine(_scratch, name)));
            Assert.StartsWith($"{name} does not fit in target 'pfs154-bare'", error.Message, StringComparison.Ordinal);
            return null;
        }

        var image = chip.Build(source, name, Path.Combine(_scratch, name));

        var run = await chip.RunAsync(image, new ChipStimulus(1000));

        Assert.True(run.Stop == ChipStop.Finished, run.ToString());
        return Encoding.ASCII.GetString(run.SerialOf(chip.ConsolePort));
    }
}
