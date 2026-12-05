using System.Globalization;
using System.Text;
using ChipSharp.Build;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// The wiring of an SD card on a board, as docs/components/sd-card-fat.md, "SD card", has it: the SPI bus and its pins,
/// the card's chip select, and a free pin for the program's result.
/// </summary>
internal sealed record SdCardWiring(string Target, int Bus, int Sck, int Tx, int Rx, int ChipSelect, int Led);

/// <summary>
/// SdCard built for a board with SPI: a program that opens a card, reads block 0 and writes the last one, which calls
/// every part of the driver, and the same program's own calls of Spi, Pin and Timing without it (the bus's runtime,
/// which any SPI device takes), so that what the driver takes of the chip's flash and RAM is the difference. The
/// baseline gives the pins to Spi.Open as constants, so its build also checks the wiring against the board.
/// </summary>
internal static class SdCardPrograms
{
    public static readonly SdCardWiring Pico = new("pico", 0, 18, 19, 16, 17, 25);
    public static readonly SdCardWiring Uno = new("uno", 0, 13, 11, 12, 10, 8);
    public static readonly SdCardWiring Ch32v003 = new("ch32v003-evt", 0, 21, 22, 23, 20, 24);
    public static readonly SdCardWiring Esp32c5 = new("esp32c5-devkitc", 0, 6, 8, 9, 10, 1);
    public static readonly SdCardWiring Esp32 = new("esp32-devkitc", 1, 18, 23, 19, 5, 25);
    public static readonly SdCardWiring Esp32s3 = new("esp32s3-devkitc", 0, 12, 11, 13, 10, 4);
    public static readonly SdCardWiring Stm8 = new("stm8s103-board", 0, 21, 22, 23, 20, 13);

    /// <summary>The program that uses all of SdCard: open, read block 0, write the last block, and the results on the LED.</summary>
    public static string Card(SdCardWiring wiring) => $$"""
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        var card = new SdCard(bus: {{wiring.Bus}}, sck: {{wiring.Sck}}, tx: {{wiring.Tx}}, rx: {{wiring.Rx}}, chipSelect: {{wiring.ChipSelect}});
        Span<byte> block = stackalloc byte[512];
        var done = card.Open() && card.ReadBlock(0, block);
        block[0] ^= 1;
        done = done && card.WriteBlock(card.BlockCount - 1, block);
        Pin.Output({{wiring.Led}});
        Pin.Write({{wiring.Led}}, done && card.HighCapacity && card.Error == SdError.None);
        """;

    /// <summary>The calls of Spi, Pin and Timing the driver makes, on the same pins, without it.</summary>
    public static string Baseline(SdCardWiring wiring) => $$"""
        using System;
        using ChipSharp.Hardware;

        Pin.Output({{wiring.ChipSelect}});
        Pin.Write({{wiring.ChipSelect}}, true);
        Spi.Open({{wiring.Bus}}, sck: {{wiring.Sck}}, tx: {{wiring.Tx}}, rx: {{wiring.Rx}}, frequency: 400_000, mode: 0);
        Span<byte> block = stackalloc byte[512];
        block.Fill(0xFF);
        Spi.Transfer({{wiring.Bus}}, block, block);
        Spi.Write({{wiring.Bus}}, block);
        Timing.DelayMicroseconds(10);
        Timing.DelayMilliseconds(1);
        Pin.Output({{wiring.Led}});
        Pin.Write({{wiring.Led}}, block[0] == 1);
        """;

    /// <summary>
    /// Builds <see cref="Card"/> and <see cref="Baseline"/> for the board, as chipsharp build -t does, and writes both
    /// sizes to the test's output: what the driver takes of flash and of RAM over the baseline, and the card program.
    /// </summary>
    public static (ulong Flash, ulong Ram, BuildResult Program) Cost(ITestOutputHelper output, string scratch, SdCardWiring wiring)
    {
        var name = "SdCard" + Clean(wiring.Target);
        var baseline = Build(scratch, name + "Baseline", Baseline(wiring), wiring.Target);
        var card = Build(scratch, name, Card(wiring), wiring.Target);
        var flash = card.Memory.Code!.Used - baseline.Memory.Code!.Used;
        var ram = card.Memory.Data!.Used - baseline.Memory.Data!.Used;
        output.WriteLine($"{wiring.Target}: baseline {baseline.Memory}");
        output.WriteLine($"{wiring.Target}: SdCard   {card.Memory}");
        output.WriteLine($"{wiring.Target}: the driver {flash} bytes of {card.Memory.Code.Region}, {ram} bytes of {card.Memory.Data.Region}");
        return (flash, ram, card);
    }

    /// <summary>Builds C# (with ChipSharp.Components) for <paramref name="target"/>, as chipsharp build -t does.</summary>
    public static BuildResult Build(string scratch, string name, string source, string target)
    {
        Directory.CreateDirectory(scratch);
        var components = PicoBuild.ComponentsAssembly;
        var dll = Path.Combine(scratch, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, components], name));
        File.Copy(components, Path.Combine(scratch, Path.GetFileName(components)), overwrite: true);
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(scratch, name),
            UseCache = false,
        });
    }

    private static string Clean(string target) => string.Concat(target.Split('-').Select(part =>
        char.ToUpperInvariant(part[0]) + part[1..]));
}

/// <summary>
/// SdCard on the Pico: all of it built, within its budget of flash over the bus's runtime and no RAM of its own; and,
/// in the rp2040js simulator with no card on SPI0 (no device: nothing new is modelled), Open saying false with NoCard
/// once its bound has passed, whether the bus reads 0x00 (the simulator's bus with nothing on it, a DO with no pull-up)
/// or 0xFF (its loopback, which sends back the 0xFF it is sent: a DO pulled up with no card), so its waits end. The
/// conversation with a real card is proven by building it only: no simulator here has an SD card.
/// </summary>
public sealed class SdCardBuildTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [PicoFact]
    public void On_the_Pico_all_of_it_takes_at_most_3_KB_of_flash_over_the_bus_and_no_RAM()
    {
        var (flash, ram, _) = SdCardPrograms.Cost(output, _scratch, SdCardPrograms.Pico);

        Assert.InRange(flash, 1024ul, 3 * 1024ul);
        Assert.Equal(0ul, ram);
    }

    [SimulatorTheory]
    [InlineData("nothing on the bus: DO reads 0x00", "")]
    [InlineData("DO pulled up: it reads 0xFF", "0=loopback@17")]
    public async Task On_the_Pico_with_no_card_Open_says_false_with_NoCard_once_its_bound_has_passed(string bus, string device)
    {
        var program = PicoBuild.Build("""
            using System;
            using System.Diagnostics;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var card = new SdCard(bus: 0, sck: 18, tx: 19, rx: 16, chipSelect: 17);
            var start = Stopwatch.GetTimestamp();
            var open = card.Open();
            var took = (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Span<byte> block = stackalloc byte[512];
            Console.WriteLine($"{open} {(int)card.Error} {(int)card.Type} {card.BlockCount}");
            Console.WriteLine($"{card.ReadBlock(0, block)} {(int)card.Error}");
            Console.WriteLine(took);
            """, "SdCardNoCard", _scratch, PicoBuild.Pico, [PicoBuild.ComponentsAssembly]);

        var run = device.Length == 0
            ? await Rp2040Simulator.RunAsync(program.Uf2, 10_000)
            : await Rp2040Simulator.RunAsync(program.Uf2, 10_000, "--spi", device);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("the program has finished", run.Stopped);
        var lines = Encoding.UTF8.GetString(run.Uart0).Split("\r\n");
        // NoCard (2), no type, no blocks; and a read before an Open that succeeded: NotOpen (1)
        Assert.Equal("False 2 0 0", lines[0]);
        Assert.Equal("False 1", lines[1]);
        // 1000 tries of CMD0, each 1 ms apart: at least 1 s, and done within 3
        var took = long.Parse(lines[2], CultureInfo.InvariantCulture);
        output.WriteLine($"{bus}: Open took {took} ms");
        Assert.InRange(took, 1000, 3000);
        // the slow clock only (clk_peri 125 MHz / (2 * 157), the fastest at or below 400 kHz): the fast one comes after
        // a card has started
        Assert.Equal(["SPI0 mode 0, 398089 Hz"], run.Output.Split('\n').Select(line => line.TrimEnd('\r'))
            .Where(line => line.Contains("SPI0 mode", StringComparison.Ordinal)).Select(line => line[(line.IndexOf(']') + 2)..]));
    }
}
