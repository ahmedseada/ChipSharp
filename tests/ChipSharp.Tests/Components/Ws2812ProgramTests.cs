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
/// ChipSharp.Components' WS2812 in a program, as chipsharp check and build see it, without building: every member
/// (an RGB chain over a <c>stackalloc</c> buffer, an RGBW one over a static array) passes the check for the Uno and for
/// the Pico, and lowers with no heap over the runtime's SPI, wait and pin functions only, with no floating-point code;
/// and a program that uses none has nothing of it. On the PC only: no chip build, no simulator.
/// </summary>
public sealed class Ws2812ProgramTests
{
    /// <summary>Every member; the bus's pins and the LED are put in for each board.</summary>
    private const string Strip = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static readonly byte[] Lamp = new byte[2 * Ws2812.BytesPerRgbwLed];

            static void Main()
            {
                Spi.Open(0, sck: SCK, tx: MOSI, rx: -1, frequency: Ws2812.Frequency, mode: Ws2812.Mode);
                Pin.Output(LED);

                Span<byte> bits = stackalloc byte[4 * Ws2812.BytesPerLed];
                var strip = new Ws2812(0, bits);
                strip.Brightness = 64;
                strip.Set(0, 255, 0, 0);
                strip.Set(1, 1, 2, 3, 4);
                strip.Fill(0, 0, 255);
                strip.Show();
                strip.Clear();
                strip.Show();

                var lamp = new Ws2812(0, Lamp, Ws2812Order.Rgbw, Ws2812Timing.Classic);
                lamp.Fill(10, 20, 30, 40);
                lamp.Show();

                Span<byte> one = stackalloc byte[Ws2812.BytesPerChannel * 3];
                Ws2812.Pixel(1, 2, 3, 0, Ws2812Order.Bgr, Ws2812Timing.V5, Ws2812.Scale(200, 100), one);
                Ws2812.Encode(0xA5, Ws2812Timing.V5, one);
                var good = strip.Count == 4 && lamp.Count == 2 && strip.Brightness == 64 && Ws2812.BufferSize(3) == 36
                    && Ws2812.Channels(Ws2812Order.Grbw) == 4 && one[0] == 0xC8;
                Pin.Write(LED, good);
            }
        }
        """;

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    [Theory]
    [InlineData("uno", 13, 11, 2)]
    [InlineData("pico", 18, 19, 25)]
    public void Every_member_passes_the_check_and_lowers_with_no_heap_over_the_runtimes_functions_only(string board,
        int sck, int mosi, int led)
    {
        var target = Shipped.Load(board);
        var assembly = Load(Strip.Replace("SCK", sck.ToString(), StringComparison.Ordinal)
            .Replace("MOSI", mosi.ToString(), StringComparison.Ordinal).Replace("LED", led.ToString(), StringComparison.Ordinal));

        var check = WholeProgramPass.Check(assembly, target);
        Assert.True(check.Problems.Count == 0, string.Join("\n", check.Problems));
        var program = WholeProgramPass.Analyze(assembly, target);
        var module = IlToTir.Lower(program);
        Assert.False(module.UsesHeap);

        var externals = module.Functions.Where(f => f.Kind == TirFunctionKind.External).Select(f => f.Name).ToHashSet();
        Assert.Superset(new HashSet<string>
            {
                "ChipSharp.Runtime.SpiOpen", "ChipSharp.Runtime.SpiWrite", "ChipSharp.Runtime.DelayMicroseconds",
                "ChipSharp.Runtime.PinOutput", "ChipSharp.Runtime.PinWrite",
            },
            externals);
        Assert.DoesNotContain(externals, name => name.Contains("Ws2812", StringComparison.Ordinal));
        Assert.Contains("ChipSharp.Components.Ws2812", program.Methods.Select(m => m.DeclaringType.FullName));

        var llvm = string.Concat(new LlvmCodeGenerator().Generate(module, target.WithoutHeap()).Files.Select(f => f.Content));
        Assert.DoesNotContain("chipsharp_new_object", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("double", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("float", llvm, StringComparison.Ordinal);
    }

    [Fact]
    public void A_program_that_does_not_use_it_has_nothing_of_it()
    {
        var program = WholeProgramPass.Analyze(Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 3_400_000, mode: 1);
                    Pin.Output(25);
                }
            }
            """), Shipped.Load("pico"));
        Assert.DoesNotContain(program.Methods,
            method => method.DeclaringType.FullName.StartsWith("ChipSharp.Components.", StringComparison.Ordinal));
    }

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "Leds");
        return IlAssembly.Load(bytes, "Leds.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}
