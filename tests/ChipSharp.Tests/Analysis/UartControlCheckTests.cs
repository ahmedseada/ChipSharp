using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// ChipSharp.Hardware's <c>Uart.Close</c> and <c>Uart.DetectBaud</c> in the whole-program pass: a target whose runtime
/// has them (<c>"uartControl": true</c>: the RP2040's, the RP2350's, the ESP32's) lets a program call them; one with serial
/// ports but without them refuses each call and says where they are, one without serial ports refuses Uart as a whole, and
/// a constant port it does not have is found as for the other methods. A program that calls them is built with their part
/// of the runtime (UartControlRuntime's chipsharp_uart_control.h), one that does not without.
/// </summary>
public sealed class UartControlCheckTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>A program that opens port 1, finds its speed and closes it: Close and DetectBaud, two places.</summary>
    private const string Detects = """
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int seen;

            static void Main()
            {
                Uart.Open(1, 4, 5, 9600);
                seen = Uart.DetectBaud(1, 100000);
                Uart.Close(1);
            }
        }
        """;

    [Theory]
    [InlineData("pico")]
    [InlineData("pico-w")]
    [InlineData("rp2350-zero")]
    public void A_target_whose_runtime_has_them_lets_a_program_call_them(string target)
    {
        var description = Targets.Load(target);
        Assert.True(description.HasCapability("uartControl"));

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Detects), description);

        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    [Fact]
    public void The_ESP32_lets_a_program_find_UART2s_speed_and_close_it()
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Detects.Replace("(1, 4, 5, 9600)", "(2, 25, 4, 9600)",
            StringComparison.Ordinal).Replace("(1, ", "(2, ", StringComparison.Ordinal).Replace("(1)", "(2)",
            StringComparison.Ordinal)), Targets.Load("esp32-devkitc"));

        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    [Theory]
    [InlineData("uno")]
    [InlineData("bluepill")]
    [InlineData("esp32c3-supermini")]
    public void A_target_with_serial_ports_but_without_them_refuses_each_call_and_says_where_they_are(string target)
    {
        var source = Detects.Replace("(1, 4, 5, 9600)", "(0, 1, 0, 9600)", StringComparison.Ordinal)
            .Replace("(1, ", "(0, ", StringComparison.Ordinal).Replace("(1)", "(0)", StringComparison.Ordinal);
        var description = Targets.Load(target);
        Assert.False(description.HasCapability("uartControl"));

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(source), description);

        Assert.False(analysis.IsSupported);
        var lines = analysis.Groups.Select(group => group.Line).ToList();
        Assert.Contains(lines, line => line.StartsWith($"Uart.DetectBaud is not in the runtime of the target '{target}' " +
            "yet (no \"uartControl\": true in its file): 1 place in Program.Main", StringComparison.Ordinal)
            && line.Contains("The Raspberry Pi Pico's and the RP2350's runtimes have Uart.Close and Uart.DetectBaud, and " +
                "the ESP32's", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith($"Uart.Close is not in the runtime of the target '{target}' yet",
            StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("host")]
    [InlineData("attiny85")]
    public void A_target_without_serial_ports_refuses_them_with_Uart(string target)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Detects), Targets.Load(target));

        Assert.False(analysis.IsSupported);
        Assert.Contains(analysis.Groups, group => group.Line.StartsWith(
            $"ChipSharp.Hardware.Uart needs a serial port (UART), and the target '{target}' has none: 3 places",
            StringComparison.Ordinal));
    }

    [Fact]
    public void A_constant_port_the_target_does_not_have_is_found_before_the_program_runs()
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Uart.Close(2);
                    Uart.DetectBaud(3, 1000);
                }
            }
            """), Targets.Load("pico"));

        Assert.Equal(
            [
                "Program.Main() at IL_0001 (call): the target 'pico' has no UART2. Its serial ports are UART0 and UART1.",
                "Program.Main() at IL_000c (call): the target 'pico' has no UART3. Its serial ports are UART0 and UART1.",
            ],
            analysis.Problems.Select(problem => problem.Line));
    }

    [Fact]
    public void A_program_that_calls_them_is_built_with_their_part_of_the_runtime_and_one_that_does_not_without()
    {
        var target = Targets.Load("pico").WithoutHeap();
        var detects = IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load(Detects), target));
        var opens = IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load("""
            using ChipSharp.Hardware;

            Uart.Open(1, 4, 5, 9600);
            Uart.WriteByte(1, 33);
            """), target));

        Assert.True(UartControlRuntime.UsedBy(detects));
        Assert.False(UartControlRuntime.UsedBy(opens));
        var header = Assert.Single(new Backend.Llvm.LlvmCodeGenerator().Generate(detects, target).Files,
            file => file.FileName == UartControlRuntime.HeaderFileName);
        Assert.Contains("chipsharp_uart_standard", header.Content, StringComparison.Ordinal);
        Assert.DoesNotContain(new Backend.Llvm.LlvmCodeGenerator().Generate(opens, target).Files,
            file => file.FileName == UartControlRuntime.HeaderFileName);
    }
}
