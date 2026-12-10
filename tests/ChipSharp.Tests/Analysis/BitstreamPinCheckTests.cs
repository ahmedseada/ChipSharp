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

    [Theory]
    [InlineData("esp32s3-devkitc", "GPIO 26", "GPIO 35", "GPIO 19", "GPIO 43", "GPIO")]
    [InlineData("esp32s3-n16r8", "pin 26 (PSRAM CS)", "pin 35 (PSRAM IO6)", "pin 19 (USB D-)", "pin 43 (UART0 TX)", "pins")]
    public void On_an_ESP32_S3_board_a_pin_the_board_keeps_cannot_be_a_bit_stream_and_its_LEDs_pins_can(string board,
        string psramCs, string psramIo6, string usb, string uart, string pinsWord)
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
        var allowed = $"A bit stream can be {pinsWord} 0 to 18, 21, 38 to 42 or 45 to 48.";
        Assert.Equal(
            [
                $"Program.Main() at IL_0064 (call): {psramCs} cannot be a bit stream on the target '{board}'. {allowed}",
                $"Program.Main() at IL_007f (call): {psramIo6} cannot be a bit stream on the target '{board}'. {allowed}",
                $"Program.Main() at IL_008c (call): {usb} cannot be a bit stream on the target '{board}'. {allowed}",
                $"Program.Main() at IL_00a7 (call): {uart} cannot be a bit stream on the target '{board}'. {allowed}",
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
