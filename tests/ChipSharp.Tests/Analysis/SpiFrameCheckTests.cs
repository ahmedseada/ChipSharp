using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// The size of an SPI frame in the check (<see cref="SpiFrameRules"/>): a constant of 1 to 16 bits passes on every target with
/// an SPI bus and without a target; another is refused, for the frames' two constructors and for Pack, whatever the target; a
/// size known only when the program runs is the chip's to check.
/// </summary>
public sealed class SpiFrameCheckTests
{
    private const string Hint = "An SPI frame has 1 to 16 bits. SPI marks no frames on the wire, so a longer one is several in a " +
        "row: 24 bits are 3 of 8.";

    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    [InlineData(16)]
    public void One_to_sixteen_bits_pass_with_and_without_a_target(int bits)
    {
        foreach (var target in new[] { null, "uno", "pico", "esp32s3-devkitc", "ch32v003-evt" })
        {
            var analysis = Check(Program($"{bits}"), target);
            Assert.True(analysis.IsSupported, analysis.Summary);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(17)]
    [InlineData(-9)]
    [InlineData(24)]
    public void Another_constant_is_refused_in_both_constructors_and_in_Pack(int bits)
    {
        foreach (var target in new[] { null, "uno", "pico" })
        {
            var lines = Check(Program($"{bits}"), target).Groups.Select(group => group.Line).ToList();

            Assert.Equal(2, lines.Count);
            Assert.StartsWith($"SPI frames of {bits} bits (SpiFrames's bits) do not exist: 2 places in the top-level statements (IL_", lines[0]);
            Assert.StartsWith($"SPI frames of {bits} bits (SpiFrames.Pack's bits) do not exist: 1 place in the top-level statements (IL_", lines[1]);
            Assert.All(lines, line => Assert.EndsWith("). " + Hint, line));
        }
    }

    [Fact]
    public void A_size_known_only_when_the_program_runs_passes()
    {
        var analysis = Check(Program("Environment.TickCount"), "pico");

        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    private static string Program(string bits) => $$"""
        using System;
        using ChipSharp.Hardware;

        Span<byte> buffer = stackalloc byte[9];
        var frames = new SpiFrames(0, {{bits}}, buffer);
        frames.Write(300);
        frames.End();
        var counted = new SpiFrames(0, {{bits}}, buffer, SpareBits.First, 1);
        counted.Write(300);
        counted.End();
        ushort[] values = [1, 2];
        Console.WriteLine(SpiFrames.Pack({{bits}}, values, buffer));
        """;

    private static AnalysisResult Check(string source, string? target) =>
        WholeProgramPass.Check(InterruptCheckTests.Load(source), target is null ? null : Targets.Load(target));
}
