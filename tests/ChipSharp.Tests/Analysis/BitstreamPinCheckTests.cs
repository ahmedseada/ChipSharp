using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// ChipSharp.Hardware's Bitstream on a board that keeps some pins for itself: a constant pin of Bitstream.Open or Write
/// that the target's "pinFunctions"."bitstream" does not list (the ESP32-S3 boards' flash, octal PSRAM, USB and UART0
/// pins) is found before the program runs; the pins it lists pass (the boards' RGB LEDs among them), and a target that
/// lists none (the Pico's: PIO reaches every GPIO) takes any (SerialAnalogRules, the ESP32's rule). The capability itself
/// is <c>Ws2812PinProgramTests</c>'.
/// </summary>
public sealed class BitstreamPinCheckTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private const string Program = """
        using System;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Span<byte> grb = stackalloc byte[3];
                Bitstream.Open(48, 300, 625, 1250, 300_000);
                Bitstream.Write(48, grb);
                Bitstream.Open(38, 300, 625, 1250, 300_000);
                Bitstream.Open(26, 300, 625, 1250, 300_000);
                Bitstream.Open(35, 300, 625, 1250, 300_000);
                Bitstream.Write(19, grb);
                Bitstream.Open(43, 300, 625, 1250, 300_000);
            }
        }
        """;

    /// <summary>
    /// The DevKitC's file says nothing of these pins' uses; the N16R8's says what each is on the board ("pinUses"), which
    /// its refusals add before the list.
    /// </summary>
    [Theory]
    [InlineData("esp32s3-devkitc", "", "", "", "")]
    [InlineData("esp32s3-n16r8", "GPIO 26 is the octal PSRAM's CS. ", "GPIO 35 is the octal PSRAM's IO6. ",
        "GPIO 19 is the USB D- of the port marked USB (the chip's USB Serial/JTAG). ",
        "GPIO 43 is UART0's TX, to the CH343P on the port marked COM: the console's. ")]
    public void On_an_ESP32_S3_board_a_pin_the_board_keeps_cannot_be_a_bit_stream_and_its_LEDs_pins_can(string board,
        string psramCs, string psramIo6, string usb, string uart)
    {
        var target = Targets.Load(board);

        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Program), target);

        // the board's plain pins, the PWM outputs' too: its RGB LED's (38, 48) among them, not the flash's, the PSRAM's,
        // USB's or UART0's
        var pins = target.Settings["pinFunctions"]!["bitstream"]!.AsArray().Select(pin => pin!.GetValue<int>()).ToList();
        Assert.Equal(target.Settings["pinFunctions"]!["pwm"]!.AsArray().Select(pin => pin!.GetValue<int>()), pins);
        Assert.Contains(48, pins);
        Assert.Contains(38, pins);
        Assert.DoesNotContain(pins, pin => pin is (>= 26 and <= 37) or 19 or 20 or 43 or 44);
        var allowed = "A bit stream can be GPIO 0 to 18, 21, 38 to 42 or 45 to 48.";
        Assert.Equal(
            [
                $"Program.Main() at IL_0064 (call): GPIO 26 cannot be a bit stream on the target '{board}'. {psramCs}{allowed}",
                $"Program.Main() at IL_007f (call): GPIO 35 cannot be a bit stream on the target '{board}'. {psramIo6}{allowed}",
                $"Program.Main() at IL_008c (call): GPIO 19 cannot be a bit stream on the target '{board}'. {usb}{allowed}",
                $"Program.Main() at IL_00a7 (call): GPIO 43 cannot be a bit stream on the target '{board}'. {uart}{allowed}",
            ],
            analysis.Problems.Select(problem => problem.Line));
    }

    [Fact]
    public void A_target_that_lists_no_bit_stream_pins_takes_any()
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(Program.Replace("48", "2", StringComparison.Ordinal)
            .Replace("38", "3", StringComparison.Ordinal).Replace("26", "4", StringComparison.Ordinal)
            .Replace("35", "5", StringComparison.Ordinal).Replace("19", "6", StringComparison.Ordinal)
            .Replace("43", "7", StringComparison.Ordinal)), Targets.Load("pico"));

        Assert.True(analysis.Problems.Count == 0, string.Join("\n", analysis.Problems));
    }
}
