using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.Esp32c5;
using ChipSharp.Runtime.Esp32s3;
using ChipSharp.Runtime.Espressif;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The ESP32-S3's runtime (wave 1) and the Espressif layer it shares with the ESP32-C5 (src/ChipSharp.Runtime.Espressif),
/// as files: both chips' runtimes ship the layer's files with their own chip header, and nothing of the C5's that moved
/// into it; each chip header's interrupt lines are what its target's "interrupts" table says, and the S3's are level-1,
/// external and level-triggered, none that ESP-IDF keeps for the radio; the S3's build takes the crystal's clock only.
/// </summary>
public sealed partial class Esp32s3RuntimeTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    [Fact]
    public void Both_chips_runtimes_ship_the_shared_layer_with_their_own_header()
    {
        foreach (var (runtime, board, header) in new (IArchRuntime, string, string)[]
                 {
                     (new Esp32c5Runtime(), "esp32c5-devkitc", Esp32c5Runtime.ChipHeaderFileName),
                     (new Esp32s3Runtime(), "esp32s3-devkitc", Esp32s3Runtime.ChipHeaderFileName),
                 })
        {
            var files = runtime.Startup(Targets.Load(board)).Files;
            Assert.Equal(files.Count, files.Select(file => file.FileName).Distinct().Count());
            Assert.All(EspressifRuntime.FileNames, name => Assert.Single(files, file => file.FileName == name));
            var glue = Assert.Single(files, file => file.FileName == EspressifRuntime.ChipGlueFileName);
            Assert.Contains($"#include \"{header}\"", glue.Content, StringComparison.Ordinal);
            Assert.Single(files, file => file.FileName == header);
            // the layer's files that use the chip's data include its header, which includes the glue (the failures use none)
            Assert.All((string[])[EspressifRuntime.RuntimeFileName, EspressifRuntime.EventsFileName, EspressifRuntime.UsbConsoleFileName],
                name => Assert.Contains("#include \"espressif.h\"", files.Single(file => file.FileName == name).Content,
                    StringComparison.Ordinal));
        }

        // what moved from the C5 into the layer is not the C5's any more
        var c5 = new Esp32c5Runtime().Startup(Targets.Load("esp32c5-devkitc")).Files.Select(file => file.FileName).ToList();
        Assert.DoesNotContain("esp32c5_usb.c", c5);
        Assert.DoesNotContain("esp32c5_interrupts.c", c5);
        Assert.DoesNotContain("esp32c5_failures.c", c5);

        Assert.Throws<ArgumentException>(() => EspressifRuntime.ChipHeader("esp32s3_chip.c"));
        Assert.Throws<ArgumentException>(() => EspressifRuntime.ChipHeader("../esp32s3_chip.h"));
    }

    /// <summary>The numbers of a chip header's #define ESP_LINE_... and S3_LINE_... lines, by name (not S3_LINE_NONE).</summary>
    private static Dictionary<string, int> Lines(string header) => LineDefinition().Matches(header)
        .Where(match => !match.Groups[1].Value.EndsWith("_NONE", StringComparison.Ordinal))
        .ToDictionary(match => match.Groups[1].Value, match => int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));

    [Fact]
    public void Each_chips_interrupt_lines_are_its_targets_and_the_S3s_are_level_1_external_and_level_triggered()
    {
        foreach (var (board, header) in new[]
                 {
                     ("esp32c5-devkitc", Esp32c5Runtime.Source(Esp32c5Runtime.ChipHeaderFileName).Content),
                     ("esp32s3-devkitc", Esp32s3Runtime.Source(Esp32s3Runtime.ChipHeaderFileName).Content),
                 })
        {
            var target = Targets.Load(board);
            var lines = Lines(header);
            Assert.Equal(target.Setting("interrupts.timer.irq"), lines["ESP_LINE_TIMER_EVENT"].ToString(CultureInfo.InvariantCulture));
            Assert.Equal(target.Setting("interrupts.pin.irq"), lines["ESP_LINE_PIN_EVENT"].ToString(CultureInfo.InvariantCulture));
            Assert.Equal(lines.Count, lines.Values.Distinct().Count());
        }

        // the S3: each line a level-1 interrupt of the core (core-isa.h's XCHAL_INTLEVEL1_MASK, the target's), none of its
        // own (6 and 7: the timer and the software interrupt) or edge-triggered (10), none ESP-IDF keeps for the radio (0,
        // 4: esp_cpu_intr.c), and none the reset value of a map register (16)
        var s3 = Targets.Load("esp32s3-devkitc");
        var level1 = Convert.ToUInt32(s3.Setting("xtensa.level1Interrupts")![2..], 16);
        var s3Lines = Lines(Esp32s3Runtime.Source(Esp32s3Runtime.ChipHeaderFileName).Content);
        Assert.Equal(["ESP_LINE_DELAY", "ESP_LINE_PIN_EVENT", "ESP_LINE_TIMER_EVENT", "ESP_LINE_USB_RECEIVE", "S3_LINE_UART_EVENT",
            "S3_LINE_UART_RECEIVE", "S3_LINE_UART0"], s3Lines.Keys.Order());
        // the uart event's line is the target's
        Assert.Equal(s3.Setting("interrupts.uart.irq"), s3Lines["S3_LINE_UART_EVENT"].ToString(CultureInfo.InvariantCulture));
        Assert.All(s3Lines, line =>
        {
            Assert.True((level1 >> line.Value & 1) != 0, $"{line.Key} {line.Value} is not level 1");
            Assert.DoesNotContain(line.Value, (int[])[0, 4, 6, 7, 10, 16]);
        });
    }

    /// <summary>
    /// espressif_spi.c names GP-SPI's registers by their offsets and bits, the same on the C5's SPI2 and the S3's SPI2 and
    /// SPI3: each is what both SVDs say (the C5's calls them SPI2_SPI_CMD, ..., SPI2_SPI_USER_SPI_DOUTDIN; the S3's
    /// SPI2_CMD, ..., SPI2_USER_DOUTDIN).
    /// </summary>
    [Fact]
    public void The_shared_SPI_files_register_offsets_and_bits_are_both_chips_SVDs()
    {
        var spi = EspressifRuntime.Source(EspressifRuntime.SpiFileName).Content;
        var c5 = Esp32c5Runtime.Source(Esp32c5Runtime.RegistersFileName).Content;
        var s3 = Esp32s3Runtime.Source(Esp32s3Runtime.RegistersFileName).Content;
        ulong Value(string header, string name)
        {
            var match = Regex.Match(header, $@"^#define {name} 0x([0-9a-f]+)u?l?\b", RegexOptions.Multiline);
            Assert.True(match.Success, $"no {name}");
            return Convert.ToUInt64(match.Groups[1].Value, 16);
        }

        // every register's offset (MISC_CS_DIS is the six CS_DIS bits, below)
        var offsets = Regex.Matches(spi, @"^#define SPI_([A-Z0-9_]+) 0x([0-9a-f]+)u\b", RegexOptions.Multiline)
            .Where(match => match.Groups[1].Value != "MISC_CS_DIS").ToList();
        Assert.True(offsets.Count >= 13, $"{offsets.Count} offsets");
        foreach (var offset in offsets)
        {
            var (name, value) = (offset.Groups[1].Value, Convert.ToUInt64(offset.Groups[2].Value, 16));
            Assert.Equal(value, Value(c5, $"SPI2_SPI_{name}_ADDRESS") - Value(c5, "SPI2_SPI_CMD_ADDRESS"));
            foreach (var controller in (string[])["SPI2", "SPI3"])
            {
                Assert.Equal(value, Value(s3, $"{controller}_{name}_ADDRESS") - Value(s3, $"{controller}_CMD_ADDRESS"));
            }
        }

        // the single bits, by the shared name and each SVD's register and field
        foreach (var (shared, register, field) in new[]
                 {
                     ("SPI_CMD_UPDATE", "CMD", "UPDATE"), ("SPI_CMD_USR", "CMD", "USR"), ("SPI_USER_DOUTDIN", "USER", "DOUTDIN"),
                     ("SPI_USER_CK_OUT_EDGE", "USER", "CK_OUT_EDGE"), ("SPI_USER_USR_MOSI", "USER", "USR_MOSI"),
                     ("SPI_USER_USR_MISO", "USER", "USR_MISO"), ("SPI_MISC_CK_IDLE_EDGE", "MISC", "CK_IDLE_EDGE"),
                     ("SPI_DMA_CONF_RX_AFIFO_RST", "DMA_CONF", "RX_AFIFO_RST"),
                     ("SPI_DMA_CONF_BUF_AFIFO_RST", "DMA_CONF", "BUF_AFIFO_RST"),
                     ("SPI_TRANS_DONE", "DMA_INT_RAW", "TRANS_DONE_INT_RAW"),
                 })
        {
            var bit = Regex.Match(spi, $@"^#define {shared} \(1u << (\d+)\)", RegexOptions.Multiline);
            Assert.True(bit.Success, shared);
            var mask = 1UL << int.Parse(bit.Groups[1].Value, CultureInfo.InvariantCulture);
            Assert.Equal(mask, Value(c5, $"SPI2_SPI_{register}_SPI_{field}_MASK"));
            Assert.Equal(mask, Value(s3, $"SPI2_{register}_{field}_MASK"));
        }

        // SPI_CLOCK's fields and MISC's six CS_DIS bits
        foreach (var (field, mask) in new[] { ("CLKCNT_L", 0x3FUL), ("CLKCNT_H", 0x3FUL << 6), ("CLKCNT_N", 0x3FUL << 12), ("CLKDIV_PRE", 0xFUL << 18) })
        {
            Assert.Equal(mask, Value(c5, $"SPI2_SPI_CLOCK_SPI_{field}_MASK"));
            Assert.Equal(mask, Value(s3, $"SPI2_CLOCK_{field}_MASK"));
        }

        Assert.Contains("#define SPI_MISC_CS_DIS 0x3fu", spi, StringComparison.Ordinal);
        Assert.Equal(0x3FUL, Enumerable.Range(0, 6).Aggregate(0UL, (all, n) => all | Value(s3, $"SPI2_MISC_CS{n}_DIS_MASK")));
        Assert.Equal(0x3FUL, Enumerable.Range(0, 6).Aggregate(0UL, (all, n) => all | Value(c5, $"SPI2_SPI_MISC_SPI_CS{n}_DIS_MASK")));
    }

    [Fact]
    public void The_S3s_build_takes_the_crystals_clock_only()
    {
        var s3 = Targets.Load("esp32s3-devkitc");
        Esp32s3Runtime.CheckClock(s3);

        var settings = s3.Settings.DeepClone().AsObject();
        settings["clockHz"] = 240000000;
        var error = Assert.Throws<ChipSharpException>(() => Esp32s3Runtime.CheckClock(WithSettings(s3, settings)));
        Assert.Contains("'clockHz' is \"240000000\"; the esp32s3 runtime runs the CPU at 40000000", error.Message, StringComparison.Ordinal);
        Assert.Throws<ChipSharpException>(() => new Esp32s3Runtime().Startup(WithSettings(s3, settings)));
    }

    private static TargetDescription WithSettings(TargetDescription target, System.Text.Json.Nodes.JsonObject settings) => new()
    {
        Name = target.Name,
        InheritanceChain = target.InheritanceChain,
        Backend = target.Backend,
        Toolchain = target.Toolchain,
        Runtime = target.Runtime,
        Triple = target.Triple,
        Cpu = target.Cpu,
        PointerSize = target.PointerSize,
        Endian = target.Endian,
        Memory = target.Memory,
        Capabilities = target.Capabilities,
        HeapSize = target.HeapSize,
        Settings = settings,
    };

    [GeneratedRegex(@"^#define ((?:ESP|S3)_LINE_[A-Z_0-9]+) (\d+)u?\s*$", RegexOptions.Multiline)]
    private static partial Regex LineDefinition();
}
