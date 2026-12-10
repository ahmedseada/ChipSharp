using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// ChipSharp.Hardware's <c>Storage</c> in the whole-program pass: only a target whose file says <c>"storage": true</c>
/// lets a program call it; <c>chipsharp check</c> refuses it on the others (the PFS154, the ESP8266 for now, the PC), and
/// in an interrupt handler on every target, as its Read, Write and Erase wait.
/// </summary>
public sealed class StorageCheckTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>A program that uses each of Storage's members once: six places.</summary>
    private const string Uses = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int sizes;
            static volatile bool done;

            static void Main()
            {
                Span<byte> bytes = stackalloc byte[4];
                sizes = Storage.Size + Storage.EraseSize + Storage.WriteSize;
                done = Storage.Read(0, bytes);
                done = Storage.Erase(0, Storage.EraseSize);
                done = Storage.Write(0, bytes);
            }
        }
        """;

    [Theory]
    [InlineData("pfs154-bare")]
    [InlineData("d1-mini")]
    [InlineData("host")]
    public void A_target_without_storage_refuses_Storage_at_each_place_that_calls_it(string target)
    {
        var description = Targets.Load(target);
        Assert.False(description.HasCapability("storage"));

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Uses), description);

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups, group => group.Line.Contains("Storage needs", StringComparison.Ordinal)).Line;
        Assert.StartsWith("ChipSharp.Hardware.Storage needs memory the program can keep data in without power, and the " +
            $"target '{target}' has none (no \"storage\": true in its file): 7 places in Program.Main", line);
        Assert.Contains("ChipSharp.Components' At24c, W25q and SdCard.", line);
    }

    [Fact]
    public void A_check_without_a_target_lets_a_program_use_Storage()
    {
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Uses)).IsSupported);
    }

    [Fact]
    public void An_interrupt_handler_cannot_read_write_or_erase_the_storage_area()
    {
        const string InHandler = """
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static volatile int size;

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
                    size = Storage.Size;
                    Storage.Read(0, bytes);
                    Storage.Write(0, bytes);
                    Storage.Erase(0, 4096);
                }
            }
            """;

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(InHandler));

        Assert.False(analysis.IsSupported);
        var lines = analysis.Problems.Select(problem => problem.Line).ToList();
        Assert.Equal(3, lines.Count(line => line.Contains("an interrupt handler cannot read, write or erase the storage " +
            "area (Storage.Read, Storage.Write, Storage.Erase)", StringComparison.Ordinal)));
        Assert.Equal(3, lines.Count);
    }
}
