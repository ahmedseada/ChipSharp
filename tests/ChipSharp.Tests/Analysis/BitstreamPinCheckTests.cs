using System.Text.RegularExpressions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// ChipSharp.Hardware's Bitstream on a board that keeps some pins for itself: a constant pin of Bitstream.Open or Write
/// that the target's "pinFunctions"."bitstream" does not list (the ESP32-S3 boards' flash, octal PSRAM, USB and UART0
/// pins) is found before the program runs; the pins it lists pass (the boards' RGB LEDs among them), and a target that
/// lists none (the Pico's: PIO reaches every GPIO) takes any (SerialAnalogRules, the ESP32's rule). The same for the pin
/// a program gives ChipSharp.Components' Ws2812Pin, refused or warned of at the program's own call. The capability itself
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

    /// <summary>A chain of ChipSharp.Components' Ws2812Pin built twice: in place, as a local (call), and as a value (newobj).</summary>
    private const string Chains = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Span<byte> colours = stackalloc byte[3];
                var led = new Ws2812Pin(PIN, colours);
                led.Show();
                new Ws2812Pin(PIN, colours, Ws2812Order.Rgb).Show();
            }
        }
        """;

    /// <summary>
    /// Ws2812Pin keeps its pin in a field, where Bitstream.Open's argument is no constant, so the constant a program gives
    /// its constructor is held to the board's list there, at the program's own call (PartPins), however C# builds the
    /// chain: the ESP32's input-only GPIO 34, and the USB D- of the S3, C3, C5 and C6 boards (on the C3 and C6 SuperMinis
    /// the only way to flash), with the reason where the board's file gives one ("pinUses").
    /// </summary>
    [Theory]
    [InlineData("esp32-devkitc", 34, "A bit stream can be GPIO 0 to 5, 12 to 19, 21 to 23, 25 to 27, 32 or 33.")]
    [InlineData("esp32s3-n16r8", 19, "GPIO 19 is the USB D- of the port marked USB (the chip's USB Serial/JTAG). A bit " +
        "stream can be GPIO 0 to 18, 21, 38 to 42 or 45 to 48.")]
    [InlineData("esp32c3-supermini", 18, "A bit stream can be GPIO 0 to 10, 20 or 21.")]
    [InlineData("esp32c5-devkitc", 13, "A bit stream can be GPIO 0 to 12 or 23 to 28.")]
    [InlineData("esp32c6-supermini", 12, "GPIO 12 is the USB D- of the board's USB-C port (the chip's USB Serial/JTAG: the " +
        "console, and the only way to flash). A bit stream can be GPIO 0 to 9 or 14 to 23.")]
    public void A_Ws2812Pin_on_a_pin_the_board_keeps_is_refused_where_the_program_gives_it(string board, int pin, string why)
    {
        var analysis = WholeProgramPass.Check(LoadWithComponents(Chains.Replace("PIN", $"{pin}", StringComparison.Ordinal)),
            Targets.Load(board));

        var refusal = $"GPIO {pin} cannot be a bit stream on the target '{board}'. {why}";
        // the program's own two places, at the constructor's call: in place (call) and as a value (newobj)
        Assert.Equal([$"(call): {refusal}", $"(newobj): {refusal}"],
            analysis.Problems.Select(problem => Regex.Replace(problem.Line, @"^Program\.Main\(\) at IL_[0-9a-f]{4} ", "")));
    }

    /// <summary>
    /// The pins a board means for something else warn of a Ws2812Pin as of a bit stream: the C6 SuperMini's BOOT button
    /// (GPIO 9) does, its RGB LED (GPIO 8), which the board means for one, does not; a pin given as no constant is the
    /// runtime's to check.
    /// </summary>
    [Fact]
    public void A_Ws2812Pin_on_a_pin_with_a_caveat_is_warned_of_but_not_on_the_boards_own_LED()
    {
        var target = Targets.Load("esp32c6-supermini");

        var boot = WholeProgramPass.Check(LoadWithComponents(Chains.Replace("PIN", "9", StringComparison.Ordinal)), target);
        var led = WholeProgramPass.Check(LoadWithComponents(Chains.Replace("PIN", "8", StringComparison.Ordinal)), target);
        var variable = WholeProgramPass.Check(LoadWithComponents(Chains.Replace("PIN", "Wiring.Pin", StringComparison.Ordinal)
            .Replace("class Program", "static class Wiring { public static int Pin = 12; }\n\nclass Program",
                StringComparison.Ordinal)), target);

        Assert.True(boot.IsSupported && led.IsSupported && variable.IsSupported,
            string.Join('\n', boot.Problems.Concat(led.Problems).Concat(variable.Problems)));
        var warning = Assert.Single(boot.WarningGroups);
        Assert.Equal("GPIO 9", warning.Api);
        Assert.Contains(": 2 places in Program.Main() ", warning.Line, StringComparison.Ordinal);
        Assert.Contains("GPIO 9 is the BOOT button (to GND) and a strapping pin", warning.Line, StringComparison.Ordinal);
        Assert.Empty(led.Warnings);
        Assert.Empty(variable.Warnings);
    }

    /// <summary>A program that references ChipSharp.Components too, its parts' methods loaded with it.</summary>
    private static ChipSharp.Frontend.Il.IlAssembly LoadWithComponents(string source) =>
        ChipSharp.Frontend.Il.IlAssembly.Load(
            CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "Leds"), "Leds.dll",
            [ChipSharp.Frontend.Il.IlAssembly.Load(PicoBuild.ComponentsAssembly)]);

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
