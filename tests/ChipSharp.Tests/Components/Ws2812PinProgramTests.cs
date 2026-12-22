using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' WS2812 on a pin (<c>Ws2812Pin</c>) and ChipSharp.Hardware's Bitstream under it, in a program,
/// as chipsharp check and build see it, without building: every member passes the check for the Pico, the Pico W and
/// the RP2350-Zero (whose chips have PIO: "bitstream": true), the ESP32-DevKitC and the ESP32-CAM (the ESP32's RMT), the
/// ESP32-S3's, C3's, C5's and C6's boards (their RMT), and the boards of the ATmega328P, the ATmega32U4 and the ATtiny85
/// (a loop counted in cycles) and lowers with no heap over the runtime's two bit stream functions; every other chip
/// refuses it, saying why, while <c>Ws2812</c> over SPI goes on passing (on the Uno too); and a program that uses neither has
/// nothing of them. On the PC only: no chip build, no simulator.
/// </summary>
public sealed class Ws2812PinProgramTests
{
    /// <summary>Every member, over a <c>stackalloc</c> chain and a static RGBW one; the pin put in for each board.</summary>
    private const string Strip = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static readonly byte[] Lamp = new byte[2 * Ws2812Pin.BytesPerRgbwLed];

            static void Main()
            {
                Span<byte> colours = stackalloc byte[4 * Ws2812Pin.BytesPerLed];
                var strip = new Ws2812Pin(PIN, colours);
                strip.Brightness = 64;
                strip.Set(0, 255, 0, 0);
                strip.Set(1, 1, 2, 3, 4);
                strip.Fill(0, 0, 255);
                strip.Show();
                strip.Clear();
                strip.Show();

                var lamp = new Ws2812Pin(3, Lamp, Ws2812Order.Rgbw, Ws2812Timing.Classic);
                lamp.Fill(10, 20, 30, 40);
                lamp.Show();

                Span<byte> one = stackalloc byte[Ws2812Pin.BytesPerLed];
                Ws2812Pin.Pixel(1, 2, 3, 0, Ws2812Order.Bgr, 100, one);
                Bitstream.Open(4, 300, 625, 1250, 300_000);
                Bitstream.Write(4, one);
                var good = strip.Count == 4 && lamp.Count == 2 && Ws2812Pin.BufferSize(3) == 9
                    && Ws2812Pin.ZeroHigh(Ws2812Timing.V5) == 300 && Ws2812Pin.OneHigh(Ws2812Timing.Classic) == 800
                    && Ws2812Pin.Period(Ws2812Timing.V5) == 1250;
                Console.WriteLine(good);
            }
        }
        """;

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    [Theory]
    [InlineData("pico", 2)]
    [InlineData("pico-w", 2)]
    [InlineData("rp2350-zero", 16)]
    [InlineData("esp32-devkitc", 18)]
    [InlineData("esp32-cam", 12)]
    [InlineData("esp32s3-devkitc", 38)]
    [InlineData("esp32s3-n16r8", 48)]
    [InlineData("esp32c3-supermini", 2)]
    [InlineData("esp32c5-devkitc", 27)]
    [InlineData("esp32c5-mini", 2)]
    [InlineData("esp32c6-supermini", 8)]
    [InlineData("uno", 6)]
    [InlineData("nano", 6)]
    [InlineData("nano-old-bootloader", 6)]
    [InlineData("atmega328p-bare", 6)]
    [InlineData("atmega328p-bare-16mhz", 6)]
    [InlineData("promicro", 6)]
    [InlineData("attiny85", 1)]
    [InlineData("digispark", 1)]
    public void Every_member_passes_the_check_on_a_chip_with_a_bit_stream_and_lowers_with_no_heap_over_it(string board,
        int pin)
    {
        var target = Shipped.Load(board);
        Assert.True(target.HasCapability("bitstream"));
        var assembly = Load(Strip.Replace("PIN", pin.ToString(), StringComparison.Ordinal));

        var check = WholeProgramPass.Check(assembly, target);
        Assert.True(check.Problems.Count == 0, string.Join("\n", check.Problems));
        var module = IlToTir.Lower(WholeProgramPass.Analyze(assembly, target));
        Assert.False(module.UsesHeap);

        var externals = module.Functions.Where(f => f.Kind == TirFunctionKind.External).Select(f => f.Name).ToHashSet();
        Assert.Superset(new HashSet<string> { "ChipSharp.Runtime.BitstreamOpen", "ChipSharp.Runtime.BitstreamWrite" }, externals);
        Assert.DoesNotContain(externals, name => name.StartsWith("ChipSharp.Runtime.Spi", StringComparison.Ordinal));
        Assert.DoesNotContain(externals, name => name.Contains("Ws2812", StringComparison.Ordinal));

        var llvm = string.Concat(new LlvmCodeGenerator().Generate(module, target.WithoutHeap()).Files.Select(f => f.Content));
        Assert.DoesNotContain("chipsharp_new_object", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("double", llvm, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ch32v003-evt")]
    [InlineData("bluepill")]
    [InlineData("blackpill-f411")]
    [InlineData("nrf52840-supermini")]
    [InlineData("weact-h743")]
    [InlineData("d1-mini")]
    [InlineData("stm8s103-board")]
    [InlineData("host")]
    public void Every_other_target_refuses_it_saying_why(string board)
    {
        var target = Shipped.Load(board);
        Assert.False(target.HasCapability("bitstream"));

        var check = WholeProgramPass.Check(Load(Strip.Replace("PIN", "2", StringComparison.Ordinal)), target);

        // Show's Open and Write in the part, and the program's own Open and Write
        Assert.False(check.IsSupported);
        Assert.Equal(4, check.Problems.Count(p => p.Feature.StartsWith("ChipSharp.Hardware.Bitstream",
            StringComparison.Ordinal)));
        Assert.Contains(check.Groups, group => group.Line.StartsWith(
            $"ChipSharp.Hardware.Bitstream needs a pin the chip times itself, and the target '{board}' has none (no " +
            "\"bitstream\": true in its file): 4 places in ", StringComparison.Ordinal)
            && group.Line.EndsWith(". Build the program for a chip that has one: the RP2040's and the RP2350's PIO (-t pico, " +
                "-t rp2350-zero), the ESP32s' RMT (-t esp32-devkitc, -t esp32s3-devkitc, -t esp32c3-supermini, " +
                "-t esp32c5-devkitc, -t esp32c6-supermini), or an AVR's loop counted in cycles (-t uno, -t nano, -t promicro, " +
                "-t attiny85, -t digispark). For WS2812 LEDs, ChipSharp.Components' Ws2812 drives them through an SPI bus's TX " +
                "instead, on the chips whose SPI clock can draw their bits (docs/components/displays.md).",
                StringComparison.Ordinal));
    }

    [Fact]
    public void Only_the_boards_of_the_RP2040_the_RP2350_the_ESP32s_and_the_AVRs_have_a_bit_stream()
    {
        var boards = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "targets", "board"), "*.json")
            .Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal).ToList();
        Assert.Contains("uno", boards);

        var with = boards.Where(board => Shipped.Load(board!).HasCapability("bitstream")).ToList();

        Assert.Equal(["atmega328p-bare", "atmega328p-bare-16mhz", "digispark", "esp32-cam", "esp32-devkitc", "esp32c3-supermini",
            "esp32c5-devkitc", "esp32c5-mini", "esp32c6-supermini", "esp32s3-devkitc", "esp32s3-n16r8", "nano",
            "nano-old-bootloader", "olimex-esp32-poe", "pico", "pico-plus2", "pico-usb", "pico-w", "promicro", "rp2040-w25q128",
            "rp2040-w25q128-usb", "rp2350-zero", "rp2350-zero-usb", "uno", "wt32-eth01"],
            with);
        Assert.All(with, board => Assert.Contains(Shipped.Load(board!).Runtime, (string[])["rp2040", "rp2350", "esp32",
            "esp32s3", "esp32c3", "esp32c5", "esp32c6", "atmega328p", "atmega32u4", "attiny85"]));
    }

    [Fact]
    public void Ws2812_over_SPI_goes_on_passing_on_the_Uno_beside_its_bit_stream()
    {
        var check = WholeProgramPass.Check(Load("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Spi.Open(0, sck: 13, tx: 11, rx: -1, frequency: Ws2812.Frequency, mode: Ws2812.Mode);
            Span<byte> bits = stackalloc byte[Ws2812.BytesPerLed];
            var led = new Ws2812(0, bits);
            led.Fill(1, 2, 3);
            led.Show();
            """), Shipped.Load("uno"));

        Assert.True(check.Problems.Count == 0, string.Join("\n", check.Problems));
    }

    [Fact]
    public void A_program_that_does_not_use_it_has_nothing_of_it()
    {
        var module = IlToTir.Lower(WholeProgramPass.Analyze(Load("""
            using ChipSharp.Hardware;

            Pin.Output(25);
            Pin.Write(25, true);
            """), Shipped.Load("pico")));

        Assert.DoesNotContain(module.Functions, f => f.Name.Contains("Bitstream", StringComparison.Ordinal)
            || f.Name.Contains("Ws2812", StringComparison.Ordinal));
    }

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "Leds");
        return IlAssembly.Load(bytes, "Leds.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}
