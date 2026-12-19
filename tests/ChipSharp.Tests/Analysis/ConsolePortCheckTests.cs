using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// ChipSharp.Hardware's <c>ConsolePort</c> in the whole-program pass: every target with a console (every chip's, the
/// Padauk chips' that only send too, and the PC's) lets a program call it, in a native build; a board without one (a
/// board file of one's own with "console": false) refuses it, and so does a build for the interpreter; Console in a program that calls it is refused on every target, and without one. A program that calls it
/// is built with the runtime's sign of it (ConsolePortRuntime's chipsharp_console_port.h), one that does not without.
/// </summary>
public sealed class ConsolePortCheckTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>A program that uses each of ConsolePort's members once: eight places.</summary>
    private const string Echoes = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int seen;

            static void Main()
            {
                ConsolePort.Open();
                Span<byte> buffer = stackalloc byte[8];
                seen = ConsolePort.Read(buffer);
                seen += ConsolePort.ReadByte();
                seen += ConsolePort.Available();
                ConsolePort.Write(buffer);
                ConsolePort.WriteByte(0x0a);
                ConsolePort.Flush();
                seen += ConsolePort.Connected() ? 1 : 0;
            }
        }
        """;

    /// <summary>The same, with the console's text too: Console.WriteLine and Console.Write, two places.</summary>
    private const string Mixes = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int seen;

            static void Main()
            {
                ConsolePort.Open();
                ConsolePort.WriteByte(1);
                Console.WriteLine("hello");
                Console.Write(seen);
            }
        }
        """;

    [Theory]
    [InlineData("pico")]
    [InlineData("pico-usb")]
    [InlineData("rp2350-zero-usb")]
    [InlineData("uno")]
    [InlineData("promicro")]
    [InlineData("attiny85")]
    [InlineData("pfs154-bare")]
    [InlineData("pms152-bare-8mhz")]
    [InlineData("stm8s103-board")]
    [InlineData("ch32v003-evt")]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32s3-devkitc")]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32c5-devkitc")]
    [InlineData("esp32c6-supermini")]
    [InlineData("d1-mini")]
    [InlineData("bluepill")]
    [InlineData("bluepill-usb")]
    [InlineData("blackpill-f411-usb")]
    [InlineData("weact-h743-usb")]
    [InlineData("nrf52840-supermini")]
    [InlineData("nrf52840-supermini-usb")]
    [InlineData("host")]
    public void Every_target_with_a_console_lets_a_program_use_ConsolePort(string target)
    {
        var description = Targets.Load(target);
        Assert.True(description.HasConsole);

        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Echoes), description).IsSupported);
        Assert.True(WholeProgramPass.Check(InterruptCheckTests.Load(Echoes)).IsSupported);
    }

    [Fact]
    public void A_board_without_a_console_refuses_ConsolePort_at_each_place_that_calls_it()
    {
        var folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var targets = new TargetLoader(TargetFiles.WithShipped(folder, ("pfs154-quiet", """
                { "name": "pfs154-quiet", "inherits": "pfs154-bare", "capabilities": { "console": false } }
                """)));

            var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Echoes), targets.Load("pfs154-quiet"));

            Assert.False(analysis.IsSupported);
            var line = Assert.Single(analysis.Groups, group => group.Line.Contains("ConsolePort", StringComparison.Ordinal)).Line;
            Assert.StartsWith("ChipSharp.Hardware.ConsolePort needs a console, and the target 'pfs154-quiet' has none: 8 " +
                "places in Program.Main", line);
            Assert.EndsWith("Build the program for a board with a console: every chip ChipSharp has one, but a board file " +
                "can turn it off (\"console\": false).", line);
        }
        finally
        {
            Scratch.Delete(folder);
        }
    }

    [Theory]
    [InlineData("esp32-devkitc")]
    [InlineData("pico")]
    public void A_build_for_the_interpreter_refuses_ConsolePort(string target)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Echoes), Targets.Load(target), "interpreter");

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith($"ChipSharp.Hardware.ConsolePort is the native code's only, and this build of the target " +
            $"'{target}' is for the interpreter: 8 places in Program.Main", line);
    }

    [Theory]
    [InlineData("esp32-devkitc")]
    [InlineData("pico-usb")]
    [InlineData("uno")]
    [InlineData("host")]
    [InlineData(null)]
    public void Console_in_a_program_that_owns_the_port_is_refused_at_each_place(string? target)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Mixes), target is null ? null : Targets.Load(target));

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith("Console cannot be used in a program that owns the console's port with " +
            "ChipSharp.Hardware.ConsolePort: its text and the program's bytes would mix on the one port: 2 places in " +
            "Program.Main", line);
    }

    [Fact]
    public void A_program_that_calls_ConsolePort_is_built_with_the_runtimes_sign_of_it_and_one_that_does_not_without()
    {
        var target = Targets.Load("esp32-devkitc").WithoutHeap();
        var owns = IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load(Echoes), target));
        var console = IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load("""
            using System;

            Console.WriteLine("hello");
            """), target));

        Assert.True(ConsolePortRuntime.UsedBy(owns));
        Assert.False(ConsolePortRuntime.UsedBy(console));
        var header = Assert.Single(new Backend.Llvm.LlvmCodeGenerator().Generate(owns, target).Files,
            file => file.FileName == ConsolePortRuntime.HeaderFileName);
        Assert.Contains("#define CHIPSHARP_CONSOLE_PORT_H", header.Content, StringComparison.Ordinal); // a sign, no more
        Assert.DoesNotContain(new Backend.Llvm.LlvmCodeGenerator().Generate(console, target).Files,
            file => file.FileName == ConsolePortRuntime.HeaderFileName);
        var pc = Targets.Load("host-c");
        Assert.Contains(new Backend.C.CCodeGenerator().Generate(
                IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load(Echoes), pc)), pc).Files,
            file => file.FileName == ConsolePortRuntime.HeaderFileName);
    }
}
