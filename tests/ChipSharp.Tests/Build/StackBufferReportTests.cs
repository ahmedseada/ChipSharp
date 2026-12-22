using ChipSharp.Build;
using ChipSharp.Frontend;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Build;

/// <summary>
/// The build's memory line and the stack-buffers wave (2026-12-22: src/ChipSharp.Frontend/StackBuffers.cs): a program that
/// keeps buffers in inline arrays ends the line with the most they take at one time and the function that takes the
/// most ("; stack buffers up to 70 bytes (70 bytes in Program.Main)"), says when that is more than the stack the target
/// reserves, and names a function with buffers that calls itself again (no bound); a program without them is reported
/// as before. The sizes of the wave's program on the chips stay within its budgets.
/// </summary>
public sealed class StackBufferReportTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Theory]
    [InlineData("uno", 70)]
    [InlineData("stm8s103-board", 70)]
    [InlineData("pico", 73)]
    [InlineData("ch32v003-evt", 73)]
    [InlineData("host", 73)]
    public void The_memory_line_ends_with_the_most_the_buffers_take_and_where(string target, int bytes)
    {
        // Mixed (the wave's probe p8): Main's own buffers are the most; 70 bytes on the chips with 2-byte pointers and
        // spans of 4 bytes, 73 where a span is 8
        var result = StackBufferPrograms.Build(StackBufferPrograms.Mixed, "Mixed", target, Path.Combine(_scratch, target));

        Assert.NotNull(result.Memory.StackBuffers);
        Assert.EndsWith($"; stack buffers up to {bytes} bytes ({bytes} bytes in Program.Main)", result.Memory.Text,
            StringComparison.Ordinal);
    }

    [Fact]
    public void On_the_Uno_the_line_is_flash_RAM_and_the_stack_then_the_buffers()
    {
        var result = StackBufferPrograms.Build(StackBufferPrograms.Mixed, "Mixed", "uno", Path.Combine(_scratch, "uno"));

        Assert.Matches(@"^flash \d+\.\d KB of 31\.5 KB \(\d+\.\d%\), RAM \d+ bytes of 2 KB \(stack 512 bytes reserved\); " +
            @"stack buffers up to 70 bytes \(70 bytes in Program\.Main\)$", result.Memory.Text);
    }

    [Fact]
    public void Buffers_over_the_stack_reserved_are_said_to_be_and_a_function_with_buffers_that_calls_itself_has_no_bound()
    {
        const string Big = """
            using System;
            using ChipSharp.Hardware;

            static class Program
            {
                static volatile byte Seed = 2;

                static int Sum(ReadOnlySpan<byte> s) { int t = 0; foreach (var b in s) t += b; return t; }

                static void Big()
                {
                    Bytes256 a = default, b = default, c = default;
                    a[0] = Seed; b[1] = Seed; c[2] = Seed;
                    Console.WriteLine(Sum(a) + Sum(b) + Sum(c));
                }

                static void Main() => Big();
            }
            """;
        const string Walk = """
            using System;
            using ChipSharp.Hardware;

            static class Program
            {
                static volatile byte Seed = 2;

                static int Sum(ReadOnlySpan<byte> s) { int t = 0; foreach (var b in s) t += b; return t; }

                static int Walk(int depth)
                {
                    Bytes16 local = default;
                    local[0] = (byte)depth;
                    return depth == 0 ? Sum(local) : Walk(depth - 1) + Sum(local);
                }

                static void Main() => Console.WriteLine(Walk(Seed));
            }
            """;

        var big = StackBufferPrograms.Build(Big, "Big", "uno", Path.Combine(_scratch, "Big"));
        var walk = StackBufferPrograms.Build(Walk, "Walk", "uno", Path.Combine(_scratch, "Walk"));

        Assert.EndsWith("; stack buffers up to 768 bytes (768 bytes in Program.Big), more than the 512 bytes of stack reserved",
            big.Memory.Text, StringComparison.Ordinal);
        Assert.EndsWith("; stack buffers 16 bytes in Program.Walk each time it calls itself again: no bound", walk.Memory.Text,
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_program_without_inline_arrays_is_reported_as_before()
    {
        var result = StackBufferPrograms.Build("""
            using System;

            static class Program
            {
                static byte Seed = 77;

                static void Main()
                {
                    Span<byte> data = stackalloc byte[] { 1, 2, Seed };
                    Console.WriteLine(data[2]);
                }
            }
            """, "Stackalloc", "uno", Path.Combine(_scratch, "Stackalloc"));
        var report = new MemoryReport("P.hex", 100, new RegionUse("flash", 3891, 32256), new RegionUse("ram", 75, 2048), 512);

        Assert.Null(result.Memory.StackBuffers);
        Assert.DoesNotContain("stack buffers", result.Memory.Text, StringComparison.Ordinal);
        Assert.Equal(report.Text, (report with { StackBuffers = null }).Text);
        Assert.Equal(report.Text + "; stack buffers up to 70 bytes (24 bytes in Program.Main)",
            (report with { StackBuffers = new StackBufferUse(70, "Program.Main", 24, null, 0) }).Text);
    }

    /// <summary>The wave's program (probe p6/p8) on each chip, within a budget a little over what it measured (its report's table).</summary>
    [Theory]
    [InlineData("uno", 4096, 96)]
    [InlineData("pico", 3072, 32)]
    [InlineData("ch32v003-evt", 3072, 64)]
    [InlineData("stm8s103-board", 6144, 48)]
    public void The_waves_program_stays_within_its_flash_and_RAM_budget(string target, int flash, int ram)
    {
        var result = StackBufferPrograms.Build(StackBufferPrograms.Mixed, "Mixed", target, Path.Combine(_scratch, target));

        var code = result.Memory.Code!.Used;
        var data = result.Memory.Data!.Used;
        Assert.True(code <= (ulong)flash, $"{target}: {code} bytes of program, over {flash}: {result.Memory.Text}");
        Assert.True(data <= (ulong)ram, $"{target}: {data} bytes of RAM, over {ram}: {result.Memory.Text}");
    }
}
