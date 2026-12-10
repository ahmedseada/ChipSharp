using System.Text;
using ChipSharp.Simulators.Devices;
using ChipSharp.Targets;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;
using static ChipSharp.Tests.Simulators.EspWs2812Chains;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// ChipSharp.Components' WS2812 on a pin (<c>Ws2812Pin</c>) and ChipSharp.Hardware's Bitstream under it on the ESP32-S3,
/// through the RMT's 4 TX channels (espressif_bitstream.h, the S3's data in esp32s3_chip.h), in chipsim: its RMT model
/// (EspRmt2) sends each channel's RAM, wrapping, with its TX_THR_EVENT, and drives the pins through the GPIO matrix, and
/// its WS2812 chains (--pin) decode the pins' edges back into colours and hold every bit to the datasheets' tables. Four
/// chains at once, one on each TX channel (a strip of 30 LEDs, 720 bits refilled as they go; an SK6812RGBW one; the
/// earlier WS2812B's timing; Bitstream itself); the example esp32s3n16r8-rgb-led as its README builds and runs it on the
/// N16R8 board; and the runtime's messages for a pin, times or a fifth pin it does not take, and a write before Open.
/// Not yet tried on a real board.
/// </summary>
public sealed class Esp32s3Ws2812Tests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>One chain on each of the RMT's 4 TX channels, the first strip long enough for 29 refills.</summary>
    private static readonly (Kind, int)[] Chains = [(Kind.Strip, 4), (Kind.Lamp, 5), (Kind.Classic, 6), (Kind.Bitstream, 7)];

    [XtensaFact]
    public void Four_chains_at_once_one_on_each_TX_channel_show_their_colours_with_every_bit_within_the_tables()
    {
        var image = BuildImage(Program(Chains), "S3Chains", "esp32s3-devkitc", _scratch);

        var run = Run("esp32s3", image, 50, Devices(Chains));

        Assert.True(run.ExitCode == 0 && run.Stopped.StartsWith("stopped: the program has finished", StringComparison.Ordinal),
            run.ToString());
        Assert.Equal(Shown(Chains), Frames(run));
        Assert.Empty(OutsideTheTables(run));
        Assert.Equal("done\r\n", Encoding.ASCII.GetString(run.SerialOf("USB")));

        // the WS2812B-V5's 300 and 625 ns of a 1250 ns bit: 12, 25 and 50 ticks of the RMT's 40 MHz; chipsim's edges are on
        // its 62.5 ns steps, so the 300 ns high, 4.8 of them, shows as 5 (312.5 ns), the rest exact (the strip's last frame,
        // all off, has no 1)
        Assert.Equal(["WS2812 GPIO4 bits: 0 is 313/938 ns, 1 is 625/625 ns", "WS2812 GPIO4 bits: 0 is 313/938 ns"],
            run.After("WS2812 GPIO4 bits"));
        Assert.Equal(["SK6812RGBW GPIO5 bits: 0 is 313/938 ns, 1 is 625/625 ns"], run.After("SK6812RGBW GPIO5 bits"));
        Assert.Equal(["WS2812 GPIO7 bits: 0 is 313/938 ns, 1 is 625/625 ns"], run.After("WS2812 GPIO7 bits"));
        // the earlier WS2812B's 400 and 800 ns: 16 and 32 ticks, shown on chipsim's steps as 375 and 812.5
        Assert.Equal(["WS2812 GPIO6 bits: 0 is 375/875 ns, 1 is 813/438 ns"], run.After("WS2812 GPIO6 bits"));

        // the 720 bits of a strip's frame take 900 us, with the interrupts held off; the frames 300 us of reset apart
        var times = run.Times("WS2812 GPIO4 ").Zip(run.After("WS2812 GPIO4 "))
            .Where(line => !line.Second.Contains("bits", StringComparison.Ordinal)).Select(line => line.First).ToList();
        Assert.Equal(3, times.Count);
        Assert.InRange(times[1] - times[0], 1.2, 1.4);
        Assert.InRange(times[2] - times[1], 1.2, 1.4);
    }

    [XtensaFact]
    [RunsLong]
    public async Task The_N16R8s_example_cycles_its_LEDs_colours_on_GPIO48_as_its_README_says()
    {
        var board = XtensaExamples.Esp32s3 with { Target = "esp32s3-n16r8" };
        var example = await board.BuildAsync("esp32s3n16r8-rgb-led", _scratch, output);

        var run = board.Run(example, board.ReadmeOptions(example.Name));

        Assert.Equal(["WS2812 GPIO48 bits: 0 is 313/938 ns, 1 is 625/625 ns"], run.After("WS2812 GPIO48 bits"));
        Assert.Empty(OutsideTheTables(run));
        // red, yellow, green, cyan, blue, magenta at an eighth (255 * 32 / 256 = 0x20), then red again, half a second apart
        Assert.Equal(["200000", "202000", "002000", "002020", "000020", "200020", "200000"],
            run.After("WS2812 GPIO48 ").Where(line => !line.Contains("bits", StringComparison.Ordinal))
                .Select(line => line["WS2812 GPIO48 ".Length..]));
        var times = run.Times("WS2812 GPIO48 ").Skip(1).ToList();
        Assert.All(times.Zip(times.Skip(1)), pair => Assert.InRange(pair.Second - pair.First, 500.2, 501));
    }

    /// <summary>The example's folder: its README, program and project, and the board's LED where the program has it.</summary>
    [Fact]
    public void The_N16R8s_example_has_a_README_with_its_commands_and_drives_the_boards_LED()
    {
        const string Example = "esp32s3n16r8-rgb-led";
        var readme = XtensaExamples.Readme(Example);
        var program = XtensaExamples.Program(Example);
        var command = @"chipsim esp32s3 chipsharp-output\esp32s3-n16r8\Esp32s3N16r8RgbLed.rom.bin --ms 3200 --pin GPIO48=ws2812";

        Assert.Contains(@"chipsharp build bin\Release\net10.0\Esp32s3N16r8RgbLed.dll -t esp32s3-n16r8", readme, StringComparison.Ordinal);
        Assert.Contains(@"chipsharp flash bin\Release\net10.0\Esp32s3N16r8RgbLed.dll -t esp32s3-n16r8", readme, StringComparison.Ordinal);
        Assert.Contains("Not yet tried on a real board", readme, StringComparison.Ordinal);
        Assert.Contains(command, readme, StringComparison.Ordinal);
        Assert.Contains(command, program, StringComparison.Ordinal);
        Assert.Contains("const int LedPin = 48;", program, StringComparison.Ordinal);
        Assert.Contains("new Ws2812Pin(LedPin, colour)", program, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"Registers\.\w+\(", program);

        // the board names its LED there
        var board = new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load("esp32s3-n16r8");
        Assert.Equal("48", board.Settings["pins"]?["RGB_LED"]?.ToString());
    }

    [XtensaTheory]
    [InlineData("Span<byte> one = stackalloc byte[3];\nBitstream.Write(5, one);",
        "System.InvalidOperationException: GPIO 5 is not a bit stream: call Bitstream.Open(5, zeroHigh, oneHigh, period, " +
        "reset) first.")]
    [InlineData("Bitstream.Open(Wrong.Pin, 300, 625, 1250, 300_000);\nstatic class Wrong { public static int Pin = 22; }",
        "System.ArgumentException: GPIO 22 does not exist: a bit stream's pin on the ESP32-S3 is GPIO0 to GPIO21 and GPIO26 " +
        "to GPIO48. (Parameter 'pin')")]
    [InlineData("Bitstream.Open(2, 625, 300, 1250, 300_000);",
        "System.ArgumentException: A bit stream's times are 0 < zeroHigh < oneHigh < period <= 1000000 ns and a reset of " +
        "0 ns or more: not 625, 300, 1250 and 300000. (Parameter 'period')")]
    [InlineData("Bitstream.Open(2, 200, 1100, 2000, 300_000);",
        "System.ArgumentException: The ESP32-S3's RMT cannot make bits of 2000 ns high for 200 or 1100 ns: at 40 MHz (25 ns " +
        "a tick) each part (a 0's and a 1's high and low) must be longer than 11 cycles of the crystal, 275 ns, and a 0's " +
        "high a tick shorter than a 1's. (Parameter 'period')")]
    [InlineData("Bitstream.Open(2, 300, 310, 1250, 300_000);",
        "System.ArgumentException: The ESP32-S3's RMT cannot make bits of 1250 ns high for 300 or 310 ns: at 40 MHz (25 ns " +
        "a tick) each part (a 0's and a 1's high and low) must be longer than 11 cycles of the crystal, 275 ns, and a 0's " +
        "high a tick shorter than a 1's. (Parameter 'period')")]
    [InlineData("for (var pin = 1; pin <= 5; pin++)\n{\n    Bitstream.Open(pin, 300, 625, 1250, 300_000);\n}",
        "System.InvalidOperationException: GPIO 5 cannot be a bit stream: the ESP32-S3's RMT has 4 TX channels, and they " +
        "drive 4 other pins already.")]
    public void The_runtime_stops_a_program_that_uses_a_bit_stream_wrongly_saying_why(string code, string message)
    {
        var image = BuildImage("using System;\nusing ChipSharp.Hardware;\n\n" + code + "\n", "S3Wrong", "esp32s3-devkitc", _scratch);

        var run = Run("esp32s3", image, 50, []);

        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.StartsWith("Unhandled exception. " + message + "\r\n", Encoding.ASCII.GetString(run.SerialOf("USB")),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The model takes a channel's settings only at CONF_UPDATE (TRM 33.3.6), as the hardware does: a program that starts a
    /// channel without it sends with the reset's settings, the carrier on among them, which the model does not do, and
    /// stops the run saying so.
    /// </summary>
    [XtensaFact]
    public void A_channel_started_without_CONF_UPDATE_has_the_resets_carrier_and_the_model_stops_saying_so()
    {
        var image = BuildImage("""
            using ChipSharp.Hardware;

            Registers.Write(0x600C0018, Registers.Read(0x600C0018) | (1u << 9));   // SYSTEM_PERIP_CLK_EN0: the RMT's clock
            Registers.Write(0x600160C0, 0x07000011u);                               // SYS_CONF: APB_FIFO_MASK, the crystal
            Registers.Write(0x60016800, 0x8001800Cu);                               // channel 0's first word
            Registers.Write(0x60016020, 0x00000101u);                               // CH0_TX_CONF0: DIV_CNT 1, TX_START
            Timing.DelayMilliseconds(1);
            """, "S3NoUpdate", "esp32s3-devkitc", _scratch);

        var run = Run("esp32s3", image, 20, []);

        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.Contains("the program started TX channel 0 of the ESP32-S3's RMT with the carrier on (CARRIER_EN, which takes " +
            "effect at CONF_UPDATE and is 1 after reset)", run.Stopped, StringComparison.Ordinal);
    }
}
