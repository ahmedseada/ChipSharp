using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// ChipSharp.Hardware's <c>ExternalFlash</c> in the whole-program pass: only a target whose file says
/// <c>"externalFlash": true</c> (the WeAct MiniSTM32H743) lets a program call it; <c>chipsharp check</c> refuses it on
/// the others, and in an interrupt handler on every target, as each of its members may wait (the first brings the flash
/// up; Write and Erase wait for it).
/// </summary>
public sealed class ExternalFlashCheckTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>A program that uses each of ExternalFlash's members once: eight places.</summary>
    private const string Uses = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int sizes;
            static volatile uint address;
            static volatile bool done;

            static void Main()
            {
                Span<byte> bytes = stackalloc byte[4];
                sizes = ExternalFlash.Size + ExternalFlash.EraseSize + ExternalFlash.WriteSize;
                address = ExternalFlash.Address;
                done = ExternalFlash.Read(0, bytes);
                done = ExternalFlash.Erase(0, ExternalFlash.EraseSize);
                done = ExternalFlash.Write(0, bytes);
            }
        }
        """;

    [Theory]
    [InlineData("stm32h743vi")]
    [InlineData("pico")]
    [InlineData("bluepill")]
    [InlineData("host")]
    public void A_target_without_an_external_flash_refuses_ExternalFlash_at_each_place_that_calls_it(string target)
    {
        var description = Targets.Load(target);
        Assert.False(description.HasCapability("externalFlash"));

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses), description);

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups,
            group => group.Line.Contains("ExternalFlash needs", StringComparison.Ordinal)).Line;
        Assert.StartsWith("ChipSharp.Hardware.ExternalFlash needs a flash chip the board's microcontroller maps into " +
            $"memory, and the target '{target}' has none (no \"externalFlash\": true in its file): 8 places in Program.Main",
            line);
        Assert.Contains("(the WeAct MiniSTM32H743, weact-h743)", line);
    }

    [Fact]
    public void The_WeAct_H743_lets_a_program_use_ExternalFlash()
    {
        var description = Targets.Load("weact-h743");
        Assert.True(description.HasCapability("externalFlash"));

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses), description);

        Assert.True(analysis.IsSupported, string.Join("\n", analysis.Problems.Select(problem => problem.Line)));
    }

    [Fact]
    public void A_check_without_a_target_lets_a_program_use_ExternalFlash()
    {
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Uses)).IsSupported);
    }

    [Fact]
    public void An_interrupt_handler_cannot_use_the_external_flash()
    {
        const string InHandler = """
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static volatile int size;
                static volatile uint address;

                static void Main()
                {
                    Timing.EveryMilliseconds(10);
                    while (true)
                    {
                    }
                }

                [Interrupt(Event.Timer)]
                static void Tick()
                {
                    Span<byte> bytes = stackalloc byte[4];
                    size = ExternalFlash.Size;
                    address = ExternalFlash.Address;
                    ExternalFlash.Read(0, bytes);
                    ExternalFlash.Write(0, bytes);
                    ExternalFlash.Erase(0, 4096);
                }
            }
            """;

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(InHandler));

        Assert.False(analysis.IsSupported);
        var lines = analysis.Problems.Select(problem => problem.Line).ToList();
        Assert.Equal(5, lines.Count(line => line.Contains("an interrupt handler cannot use the external flash " +
            "(ExternalFlash's members)", StringComparison.Ordinal)));
        Assert.Equal(5, lines.Count);
    }
}
