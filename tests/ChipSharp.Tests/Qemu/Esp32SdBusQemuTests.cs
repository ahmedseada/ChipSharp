using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Qemu;

/// <summary>
/// The SD bus of the original ESP32 (SdBus, and SdCardSdio over it) in Espressif's QEMU, whose esp32 machine has the chip's SD
/// host with a card of the test's: a card opened, blocks written and read at each alignment of the program's array, the card's
/// last block and the one after it, commands that fail and good blocks after them, the bus closed and opened again, the clocks
/// it makes, and no card; what was written is in the card's file. And the messages of what the program did wrong. QEMU models
/// no clock, no pads and no PLL: nothing here is proof of those.
/// </summary>
public sealed class Esp32SdBusQemuTests : IDisposable
{
    private const string Pins = "clock: 14, command: 15, data0: 2, data1: 4, data2: 12, data3: 13";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [QemuTheory]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32-cam")]
    [RunsLong]
    public async Task Blocks_go_to_the_card_and_back_at_every_alignment_and_after_a_failed_command(string target)
    {
        var card = Path.Combine(Directory.CreateDirectory(_scratch).FullName, "card.img");
        var before = new byte[4 << 20];
        (before[0], before[511], before[^1]) = (17, 34, 51);
        await File.WriteAllBytesAsync(card, before);

        var run = await RunAsync($$"""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            SdBus.Open({{Pins}});
            Console.WriteLine($"{SdBus.Clock(25_000_000)} {SdBus.Clock(20_000_000)} {SdBus.Clock(19_999_999)} {SdBus.Clock(400_000)} {SdBus.Clock(390_000)} {SdBus.Clock(39_216)}");
            SdBus.Close();
            var card = new SdCardSdio({{Pins}});
            Console.WriteLine($"open {card.Open()}, {card.BlockCount} blocks");
            Span<byte> block = stackalloc byte[512];
            Span<byte> back = stackalloc byte[516];
            Console.WriteLine($"first {card.ReadBlock(0, block)} {block[0]} {block[511]}");
            for (var offset = 0; offset < 4; offset++)
            {
                for (var i = 0; i < 512; i++)
                {
                    block[i] = (byte)(i * 7 + offset + (i >> 8));
                }

                back.Fill(238);
                var wrote = card.WriteBlock((uint)(100 + offset), block);
                var read = card.ReadBlock((uint)(100 + offset), back.Slice(offset, 512));
                var beside = (offset == 0 || back[offset - 1] == 238) && (offset == 4 || back[Math.Min(offset + 512, 515)] == 238);
                Console.WriteLine($"{offset}: {wrote} {read} {back.Slice(offset, 512).SequenceEqual(block)} {(offset == 3 || beside)}");
            }

            // the card's last block, and the one that is none
            Console.WriteLine($"last {card.ReadBlock(card.BlockCount - 1, block)} {block[511]}, past {card.ReadBlock(card.BlockCount, block)} {card.Error}");

            // past the card on the bus itself, and a command the card does not have: each fails, and a good block follows
            for (var i = 0; i < 512; i++)
            {
                block[i] = (byte)(i * 3 + 1);
            }

            Console.WriteLine($"write {card.WriteBlock(200, block)}");
            Console.WriteLine($"past {SdBus.Read(17, 4_026_531_840, back[..512]) != SdBusResult.Done}, then {card.ReadBlock(200, back[..512])} {back[..512].SequenceEqual(block)}");
            back.Clear();
            Console.WriteLine($"no command {SdBus.Command(5, 0, SdResponse.ShortNoCrc)}, then {card.ReadBlock(200, back[..512])} {back[..512].SequenceEqual(block)}");
            SdBus.Close();
            Console.WriteLine($"again {card.Open()} {card.ReadBlock(200, back[..512])} {back[..512].SequenceEqual(block)}");
            """, target, card);

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal(
        [
            "20000000 20000000 10000000 400000 384615 39215",                    // 20 MHz, and 20 MHz / 2 to 510
            "open True, 8192 blocks", "first True 17 34", "0: True True True True", "1: True True True True", "2: True True True True",
            "3: True True True True", "last True 51, past False OutOfRange", "write True", "past True, then True True",
            "no command NoResponse, then True True", "again True True True",
        ], Lines(run));
        var after = await File.ReadAllBytesAsync(card);
        Assert.Equal(before[..(100 * 512)], after[..(100 * 512)]);
        for (var offset = 0; offset < 4; offset++)
        {
            Assert.Equal(Enumerable.Range(0, 512).Select(i => (byte)(i * 7 + offset + (i >> 8))), after[((100 + offset) * 512)..((101 + offset) * 512)]);
        }

        Assert.Equal(Enumerable.Range(0, 512).Select(i => (byte)(i * 3 + 1)), after[(200 * 512)..(201 * 512)]);
        Assert.Equal(before[(201 * 512)..], after[(201 * 512)..]);
    }

    [QemuFact]
    public async Task Without_a_card_Open_is_false_soon()
    {
        var run = await RunAsync($$"""
            using System;
            using ChipSharp.Components;

            var card = new SdCardSdio({{Pins}});
            Console.WriteLine($"{card.Open()} {card.Error}");
            """, "esp32-devkitc", card: null);

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal(["False NoCard"], Lines(run));
    }

    [QemuTheory]
    [InlineData("SdBus.Open(clock: 14, command: 23 + s_none, data0: 2, data1: 4, data2: 12, data3: 13);",
        "System.ArgumentException: GPIO 23 cannot be the SD bus's command line: on the ESP32 the bus is GPIO 14 (clock), 15 (command), 2, " +
        "4, 12 and 13 (data 0 to 3), and no other pins. (Parameter 'command')")]
    [InlineData("SdBus.Open(14, 15, 2, 4, 12, 13); SdBus.Clock(39_215 + s_none);",
        "System.ArgumentOutOfRangeException: An SD bus clock of 39215 Hz is not one the ESP32 makes: it makes 20 MHz and 20 MHz / 2 to 510, " +
        "39216 Hz at least. (Parameter 'hertz')")]
    [InlineData("SdBus.Open(14, 15, 2, 4, 12, 13); SdBus.Close(); SdBus.Command(0, 0, SdResponse.None);",
        "System.InvalidOperationException: The SD bus is not open: call SdBus.Open(clock, command, data0, data1, data2, data3) first.")]
    public async Task What_the_bus_cannot_do_stops_the_program_with_what_it_can(string body, string message)
    {
        var run = await RunAsync($$"""
            using ChipSharp.Hardware;

            class Program
            {
                static volatile int s_none;                                      // 0, which the check does not know

                static void Main()
                {
                    {{body}}
                }
            }
            """, "esp32-devkitc", card: null);

        Assert.True(run.Stop == QemuStop.Failed, run.ToString());
        Assert.Contains("Unhandled exception. " + message, run.Text);
    }

    private async Task<QemuRun> RunAsync(string source, string target, string? card)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_scratch, target)).FullName;
        var dll = Path.Combine(folder, "SdBus.dll");
        await File.WriteAllBytesAsync(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "SdBus"));
        File.Copy(PicoBuild.ComponentsAssembly, Path.Combine(folder, "ChipSharp.Components.dll"));
        File.Copy(PicoBuild.HardwareAssembly, Path.Combine(folder, "ChipSharp.Hardware.dll"));
        var output = Path.Combine(folder, "out");
        var (exitCode, _, error) = await ChipSharpCli.RunAsync("build", dll, "-t", target, "-o", output, "--no-cache", "--keep");
        Assert.True(exitCode == 0, error);
        var image = Path.Combine(output, "SdBus.bin");

        return await EspQemu.RunAsync(new QemuOptions
        {
            Machine = QemuMachine.Esp32,
            Flash = image,
            Symbols = Path.ChangeExtension(image, ".elf"),
            PsramMegabytes = target == "esp32-cam" ? 4 : null,
            SdCard = card,
            Milliseconds = 8_000,
        });
    }

    private static string[] Lines(QemuRun run) => run.Text.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
}
