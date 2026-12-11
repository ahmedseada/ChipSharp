using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.Atmega328p;
using ChipSharp.Runtime.Ch32v003;
using ChipSharp.Runtime.Esp32;
using ChipSharp.Runtime.Esp32c5;
using ChipSharp.Runtime.Esp32s3;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Runtime.Rp2040;
using ChipSharp.Runtime.Stm8s103;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Contract;

/// <summary>
/// Pin.Output leaves a pin's output latch as it is, on every chip (chipsharp_hardware.h): its function, as each chip's
/// runtime ships it, writes no register that sets the latch low or lets the pin go, only the one that makes it drive. So
/// an output made one again keeps its level (no release that a TM1637's clock would take for an edge) and a Pin.Write
/// before it sets the level it starts at (no twitch of an active-low relay at start-up). Pin.Low still writes the latch
/// low before the pin drives; and the ESP32's Pwm.Stop, as the C5's and the S3's, frees an LEDC timer without pausing it
/// (a paused timer never overflows, so a stopped channel never takes its stop). These read the code the runtimes ship;
/// what the pin then does is the chip's, which a simulator or a board shows.
/// </summary>
public sealed class PinLevelContractTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>
    /// Each chip's board; what Pin.Output must not write (by the runtime's own names: the latch's clear, the output
    /// enable's clear); what it writes to drive the pin; and what Pin.Low writes, in this order (the latch low, then the
    /// pin driven; the PFS154's port B, then A).
    /// </summary>
    public static TheoryData<string, string[], string, string[]> Chips => new()
    {
        { "uno", ["PORT_REGISTER"], "DDR_REGISTER", ["REG(port + PORT_REGISTER) &=", "REG(port + DDR_REGISTER) |="] },
        { "pico", ["SIO_GPIO_OUT_CLR", "SIO_GPIO_OE_CLR"], "SIO_GPIO_OE_SET", ["REG(SIO_GPIO_OUT_CLR)", "REG(SIO_GPIO_OE_SET)"] },
        { "esp32c5-devkitc", ["W1TC"], "GPIO_ENABLE_W1TS", ["GPIO_OUT_W1TC", "GPIO_ENABLE_W1TS"] },
        { "esp32s3-devkitc", ["W1TC"], "GPIO_ENABLE_W1TS", ["GPIO_OUT_W1TC", "GPIO_ENABLE_W1TS"] },
        { "esp32-devkitc", ["_CLEAR"], "ESP32_GPIO_ENABLE_SET", ["ESP32_GPIO_OUT_CLEAR", "ESP32_GPIO_ENABLE_SET"] },
        { "ch32v003-evt", ["CH32_BCR", "CH32_BSHR"], "CH32_CFG_OUTPUT", ["CH32_BCR", "CH32_CFG_OUTPUT"] },
        { "stm8s103-board", ["PORT_ODR"], "PORT_DDR", ["port[PORT_ODR] &=", "port[PORT_DDR] |="] },
        { "pfs154-bare", ["mov.io IO_PA,", "mov.io IO_PB,"], "mov.io IO_PAC, a",
            ["mov.io IO_PB, a", "mov.io IO_PBC, a", "mov.io IO_PA, a", "mov.io IO_PAC, a"] },
    };

    [Theory]
    [MemberData(nameof(Chips))]
    public void Pin_Output_drives_the_pin_at_its_latch_and_writes_neither_the_latch_nor_a_release(string board,
        string[] never, string drives, string[] low)
    {
        var files = RuntimeFiles(Targets.Load(board));

        var output = Body(files, "ChipSharp_Runtime_PinOutput");
        Assert.All(never, name => Assert.False(output.Contains(name, StringComparison.Ordinal),
            $"Pin.Output on {board} writes {name}:\n{output}"));
        Assert.Contains(drives, output, StringComparison.Ordinal);

        // Pin.Low: as Pin.Write low then Pin.Output, so it never drives high on its way
        var pinLow = Body(files, "ChipSharp_Runtime_PinLow");
        var at = 0;
        foreach (var step in low)
        {
            var next = pinLow.IndexOf(step, at, StringComparison.Ordinal);
            Assert.True(next >= 0, $"Pin.Low on {board} has no {step} after the step before:\n{pinLow}");
            at = next + step.Length;
        }
    }

    [Theory]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32c5-devkitc")]
    [InlineData("esp32s3-devkitc")]
    public void Pwm_Stop_frees_the_LEDCs_timer_without_pausing_it_as_ESP_IDFs_ledc_stop(string board)
    {
        var stop = Body(RuntimeFiles(Targets.Load(board)), "ChipSharp_Runtime_PwmStop");

        Assert.DoesNotContain("PAUSE", stop, StringComparison.Ordinal);
        Assert.Contains("SIG_OUT_EN", stop, StringComparison.Ordinal); // the channel's signal off, as ledc_stop
    }

    /// <summary>The body of the one function <paramref name="name"/> the runtime defines: C to its closing brace, or assembly from its label.</summary>
    private static string Body(IReadOnlyList<GeneratedFile> files, string name)
    {
        var c = new Regex($@"\b{Regex.Escape(name)}\([^;{{]*\)[^;{{]*\n?\{{");
        var label = $"\n_{name}::";
        var found = files.Select(f => (File: f, Text: f.Content.ReplaceLineEndings("\n")))
            .Select(f => (f.File, f.Text, Match: c.Match(f.Text), Label: f.Text.IndexOf(label, StringComparison.Ordinal)))
            .Where(f => f.Match.Success || f.Label >= 0)
            .ToList();
        var (_, text, match, at) = Assert.Single(found);
        if (match.Success)
        {
            var end = text.IndexOf("\n}", match.Index, StringComparison.Ordinal);
            return text[match.Index..end];
        }

        var next = text.IndexOf("::", at + label.Length, StringComparison.Ordinal);
        return next < 0 ? text[at..] : text[at..next];
    }

    /// <summary>Every file of the target's runtime, as a build takes them.</summary>
    private static List<GeneratedFile> RuntimeFiles(TargetDescription target)
    {
        var runtime = target.Runtime switch
        {
            "rp2040" => (IArchRuntime)new Rp2040Runtime(),
            "atmega328p" => new Atmega328pRuntime(),
            "padauk" => new PadaukRuntime(),
            "stm8s103f3" => new Stm8s103Runtime(),
            "esp32c5" => new Esp32c5Runtime(),
            "esp32" => new Esp32Runtime(),
            "esp32s3" => new Esp32s3Runtime(),
            "ch32v003" => new Ch32v003Runtime(),
            _ => throw new InvalidOperationException(target.Runtime),
        };
        return [.. runtime.Startup(target).Files, .. runtime.InterruptEntry(target).Files];
    }
}
