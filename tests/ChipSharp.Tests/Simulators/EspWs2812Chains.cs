using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Devices;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// The programs and the readings of the WS2812 tests on the ESP32-S3, C3, C5 and C6 (their bit streams on the RMT's TX
/// channels, espressif_bitstream.h), in chipsim with its WS2812 chains on the pins (--pin, <see cref="Ws2812Pin"/>): chains
/// of ChipSharp.Components' Ws2812Pin and of Bitstream itself, each of a kind the decoder holds to its tables, built for a
/// board as chipsharp build builds them (ChipSharp.Components next to the program), and what each chain shows.
/// <list type="bullet">
/// <item><see cref="Kind.Strip"/>: 30 RGB LEDs at the WS2812B-V5's times, 720 bits, 15 times the channel's block of 48
/// words: refilled 29 times as it goes; three frames (a colour each LED, then all one colour, then off).</item>
/// <item><see cref="Kind.Lamp"/>: 2 SK6812RGBW LEDs (32 bits each).</item>
/// <item><see cref="Kind.Classic"/>: one LED at the earlier WS2812B's times (Ws2812Timing.Classic).</item>
/// <item><see cref="Kind.Bitstream"/>: Bitstream.Open and Write themselves, 3 bytes.</item>
/// </list>
/// </summary>
internal static partial class EspWs2812Chains
{
    public enum Kind
    {
        Strip,
        Lamp,
        Classic,
        Bitstream,
    }

    /// <summary>The program of the chains, on their pins, in order.</summary>
    public static string Program(params (Kind Kind, int Pin)[] chains)
    {
        var text = new StringBuilder("using System;\nusing ChipSharp.Components;\nusing ChipSharp.Hardware;\n\n");
        foreach (var (kind, pin) in chains)
        {
            text.Append(kind switch
            {
                Kind.Strip => $$"""
                    Span<byte> strip{{pin}} = stackalloc byte[30 * Ws2812Pin.BytesPerLed];
                    var leds{{pin}} = new Ws2812Pin({{pin}}, strip{{pin}});
                    for (var i = 0; i < 30; i++)
                    {
                        leds{{pin}}.Set(i, i, 255 - i, i * 8);
                    }

                    leds{{pin}}.Show();
                    leds{{pin}}.Fill(0x12, 0x34, 0x56);
                    leds{{pin}}.Show();
                    leds{{pin}}.Clear();
                    leds{{pin}}.Show();

                    """,
                Kind.Lamp => $$"""
                    Span<byte> white{{pin}} = stackalloc byte[2 * Ws2812Pin.BytesPerRgbwLed];
                    var lamp{{pin}} = new Ws2812Pin({{pin}}, white{{pin}}, Ws2812Order.Rgbw);
                    lamp{{pin}}.Fill(10, 20, 30, 40);
                    lamp{{pin}}.Set(1, 1, 2, 3, 255);
                    lamp{{pin}}.Show();

                    """,
                Kind.Classic => $$"""
                    Span<byte> one{{pin}} = stackalloc byte[Ws2812Pin.BytesPerLed];
                    var earlier{{pin}} = new Ws2812Pin({{pin}}, one{{pin}}, Ws2812Order.Grb, Ws2812Timing.Classic);
                    earlier{{pin}}.Set(0, 1, 2, 3);
                    earlier{{pin}}.Show();

                    """,
                _ => $$"""
                    Bitstream.Open({{pin}}, 300, 625, 1250, 300_000);
                    Span<byte> grb{{pin}} = stackalloc byte[3];
                    grb{{pin}}[0] = 0x01;
                    grb{{pin}}[1] = 0x80;
                    grb{{pin}}[2] = 0xff;
                    Bitstream.Write({{pin}}, grb{{pin}});

                    """,
            });
        }

        return text.Append("Console.WriteLine(\"done\");\n").ToString();
    }

    /// <summary>The WS2812 chains on the pins, a device each as the decoder takes it.</summary>
    public static IReadOnlyList<PinDevice> Devices(params (Kind Kind, int Pin)[] chains) =>
    [
        .. chains.Select(chain => new PinDevice("GPIO" + chain.Pin.ToString(CultureInfo.InvariantCulture), chain.Kind switch
        {
            Kind.Lamp => "sk6812rgbw",
            Kind.Classic => "ws2812-classic",
            _ => "ws2812",
        })),
    ];

    /// <summary>What the chains show, in order: each frame's line.</summary>
    public static IReadOnlyList<string> Shown(params (Kind Kind, int Pin)[] chains) =>
    [
        .. chains.SelectMany(chain => chain.Kind switch
        {
            Kind.Strip =>
            [
                $"WS2812 GPIO{chain.Pin} " + string.Join(' ', Enumerable.Range(0, 30).Select(i =>
                    string.Create(CultureInfo.InvariantCulture, $"{i:x2}{255 - i:x2}{i * 8:x2}"))),
                $"WS2812 GPIO{chain.Pin} " + string.Join(' ', Enumerable.Repeat("123456", 30)),
                $"WS2812 GPIO{chain.Pin} " + string.Join(' ', Enumerable.Repeat("000000", 30)),
            ],
            Kind.Lamp => [$"SK6812RGBW GPIO{chain.Pin} 0a141e28 010203ff"],
            Kind.Classic => [$"WS2812 GPIO{chain.Pin} 010203"],
            _ => (string[])[$"WS2812 GPIO{chain.Pin} 8001ff"],               // green 0x01, red 0x80, blue 0xff
        }),
    ];

    /// <summary>
    /// <paramref name="source"/> compiled with ChipSharp.Hardware and ChipSharp.Components (next to the program, where the
    /// build finds it) and built for <paramref name="target"/> as chipsharp build builds it: the ROM-direct image.
    /// </summary>
    public static string BuildImage(string source, string name, string target, string scratch)
    {
        var folder = Path.Combine(scratch, name);
        Directory.CreateDirectory(folder);
        var components = PicoBuild.ComponentsAssembly;
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, components], name));
        File.Copy(components, Path.Combine(folder, Path.GetFileName(components)), overwrite: true);
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, target),
            UseCache = false,
        }).FlashPath;
    }

    /// <summary>Runs the image in chipsim's <paramref name="chip"/> with the chains on their pins.</summary>
    public static SimulationResult Run(string chip, string image, double milliseconds, IReadOnlyList<PinDevice> devices) =>
        Simulation.Run(new SimulationOptions { Chip = chip, Image = image, Milliseconds = milliseconds, PinDevices = devices });

    /// <summary>The colours each frame of every chain showed, as printed, in order.</summary>
    public static List<string> Frames(SimulationResult run) => [.. run.Lines.Where(line => line.Length > 16)
        .Select(line => line[16..]).Where(text => FrameLine().IsMatch(text))];

    /// <summary>The lines of the chains that say a bit was outside a table ("WS2812 GPIO4 a 0 is high ...").</summary>
    public static List<string> OutsideTheTables(SimulationResult run) =>
        [.. run.Lines.Where(line => line.Contains(" wants ", StringComparison.Ordinal))];

    /// <summary>A frame's line: the chain and the colours of its LEDs, in hex.</summary>
    [GeneratedRegex(@"^(WS2812|SK6812RGBW) GPIO\d+( [0-9a-f]{6,8})+$")]
    private static partial Regex FrameLine();
}
