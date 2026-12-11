using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Components;
using ChipSharp.Runtime.Esp32c3;
using ChipSharp.Runtime.Esp32c5;
using ChipSharp.Runtime.Esp32c6;
using ChipSharp.Runtime.Esp32s3;
using ChipSharp.Runtime.Espressif;
using ChipSharp.Simulators.Esp32;
using ChipSharp.Targets;
using ChipSharp.Tests.Components;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Contract;

/// <summary>
/// The bit streams on the RMT of the ESP32-S3, C3, C5 and C6 (espressif_bitstream.h, which espressif_pwm.c compiles in
/// its object where the chip's header has an RMT, so that a program that never uses Bitstream stays as it was: an ESP
/// image carries the SHA-256 of the whole ELF file): which chips ship it and define both functions; the registers and
/// bits the C and chipsim's model (EspRmt2) count on, against each chip's SVD as ChipSharp.Chips writes it into the chip's
/// header, and the chip's data (the RAM, the GPIO matrix's signal) against ESP-IDF v6.1.1; and the ticks the runtime
/// makes of a WS2812's times at each chip's crystal, worked out here as the C works them out, every time within the
/// datasheets' tables. Not yet tried on a real board.
/// </summary>
public sealed partial class EspressifBitstreamRuntimeTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly string[] Functions =
    [
        "void ChipSharp_Runtime_BitstreamOpen(chipsharp_i32 pin, chipsharp_i32 zero_high, chipsharp_i32 one_high,",
        "void ChipSharp_Runtime_BitstreamWrite(chipsharp_i32 pin, const chipsharp_u8 *data, chipsharp_i32 count)",
    ];

    [Fact]
    public void The_chips_with_an_RMT_compile_the_shared_bit_streams_in_the_PWM_files_object()
    {
        var shared = EspressifRuntime.Source(EspressifRuntime.BitstreamFileName).Content.ReplaceLineEndings("\n");
        Assert.All(Functions, function => Assert.Contains("\n" + function, shared, StringComparison.Ordinal));
        Assert.Contains($"#ifdef ESP_RMT_TX_CHANNELS\n#include \"{EspressifRuntime.BitstreamFileName}\"\n#endif",
            EspressifRuntime.Source(EspressifRuntime.PwmFileName).Content.ReplaceLineEndings("\n"), StringComparison.Ordinal);

        foreach (var (files, header, channels) in new[]
        {
            (new Esp32s3Runtime().Startup(Targets.Load("esp32s3-devkitc")).Files, Esp32s3Runtime.ChipHeaderFileName, 4),
            (new Esp32c3Runtime().Startup(Targets.Load("esp32c3-supermini")).Files, Esp32c3Runtime.ChipHeaderFileName, 2),
            (new Esp32c5Runtime().Startup(Targets.Load("esp32c5-devkitc")).Files, Esp32c5Runtime.ChipHeaderFileName, 2),
            (new Esp32c6Runtime().Startup(Targets.Load("esp32c6-supermini")).Files, Esp32c6Runtime.ChipHeaderFileName, 2),
        })
        {
            var chip = Assert.Single(files, f => f.FileName == header).Content;
            Assert.Equal(channels > 0, chip.Contains($"#define ESP_RMT_TX_CHANNELS {channels}\r", StringComparison.Ordinal)
                || chip.Contains($"#define ESP_RMT_TX_CHANNELS {channels}\n", StringComparison.Ordinal));
            Assert.Equal(channels > 0, files.Any(f => f.FileName == EspressifRuntime.BitstreamFileName));
            Assert.DoesNotContain(files, f => f.FileName.EndsWith("bitstream.c", StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// A chip's RMT as the C and chipsim's model take it: its base, the register names its SVD gives (the C5's are
    /// TX_CH0CONF0 and the like, the others' CH0_TX_CONF0), and its data from ESP-IDF v6.1.1 (RMTMEM, ld/&lt;chip&gt;.peripherals.ld;
    /// RMT_SIG_OUT0_IDX, gpio_sig_map.h; RMT_LL_TX_CANDIDATES_PER_INST, rmt_ll.h).
    /// </summary>
    public static TheoryData<string, ulong, string, string, string, string, string> Chips => new()
    {
        { "esp32s3", 0x6001_6000UL, "RMT_CH0_TX_CONF0", "RMT_CH3_TX_CONF0", "", "RMT_CH4_RX_CONF0", "RMT_CH0_TX_STATUS" },
        { "esp32c3", 0x6001_6000UL, "RMT_CH0_TX_CONF0", "RMT_CH1_TX_CONF0", "", "RMT_CH2_RX_CONF0", "RMT_CH0_TX_STATUS" },
        { "esp32c5", 0x6000_6000UL, "RMT_TX_CH0CONF0", "RMT_TX_CH1CONF0", "_CH0", "RMT_RX_CH0CONF0", "RMT_TX_CH0STATUS" },
        { "esp32c6", 0x6000_6000UL, "RMT_CH0_TX_CONF0", "RMT_CH1_TX_CONF0", "", "RMT_CH2_RX_CONF0", "RMT_CH0_TX_STATUS" },
    };

    private static EspRmt2Layout Layout(string chip) => chip switch
    {
        "esp32s3" => EspRmt2Layout.Esp32s3,
        "esp32c3" => EspRmt2Layout.Esp32c3,
        "esp32c5" => EspRmt2Layout.Esp32c5,
        _ => EspRmt2Layout.Esp32c6,
    };

    private static (string Header, int Channels, ulong Ram, int Signal0) Data(string chip) => chip switch
    {
        "esp32s3" => (Esp32s3Runtime.ChipHeaderFileName, 4, 0x6001_6800UL, 81),
        "esp32c3" => (Esp32c3Runtime.ChipHeaderFileName, 2, 0x6001_6400UL, 51),
        "esp32c5" => (Esp32c5Runtime.ChipHeaderFileName, 2, 0x6000_6400UL, 64),
        _ => (Esp32c6Runtime.ChipHeaderFileName, 2, 0x6000_6400UL, 71),
    };

    [Theory]
    [MemberData(nameof(Chips))]
    public void The_RMTs_registers_are_where_the_C_and_the_model_count_on_them_being(string chip, ulong rmt, string conf0,
        string lastConf0, string fieldSuffix, string rxConf0, string txStatus)
    {
        var registers = File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Chips", "Generated", chip + "_registers.h"));
        ulong Value(string name) => Define(registers, name);
        ulong Position(string register, string field) => Value($"{register}_{field}{fieldSuffix}_POS");
        var layout = Layout(chip);
        var (header, channels, ram, signal0) = Data(chip);

        // the registers, from the RMT's base (channel n's 4n on)
        Assert.Equal(rmt + layout.TxConf0, Value(conf0 + "_ADDRESS"));
        Assert.Equal(rmt + layout.TxConf0 + 4u * (ulong)(channels - 1), Value(lastConf0 + "_ADDRESS"));
        Assert.Equal(rmt + layout.RxConf0, Value(rxConf0 + "_ADDRESS"));
        Assert.Equal(rmt + layout.TxStatus, Value(txStatus + "_ADDRESS"));
        Assert.Equal(rmt + layout.IntRaw, Value("RMT_INT_RAW_ADDRESS"));
        Assert.Equal(rmt + layout.IntRaw + 12, Value("RMT_INT_CLR_ADDRESS"));
        Assert.Equal(rmt + layout.CarrierDuty, Value("RMT_CH0CARRIER_DUTY_ADDRESS"));
        Assert.Equal(rmt + layout.TxLim, Value("RMT_CH0_TX_LIM_ADDRESS"));
        Assert.Equal(rmt + layout.SysConf, Value("RMT_SYS_CONF_ADDRESS"));
        Assert.Equal(rmt + layout.TxSim, Value("RMT_TX_SIM_ADDRESS"));
        Assert.Equal(rmt + layout.RefCntRst, Value("RMT_REF_CNT_RST_ADDRESS"));
        Assert.Equal(rmt + 0xCC, Value("RMT_DATE_ADDRESS"));
        Assert.Equal((channels, ram - rmt, signal0), (layout.TxChannels, (ulong)layout.Ram, layout.Signal0));

        // CHn_TX_CONF0's bits, the C's and the model's
        var c = EspressifRuntime.Source(EspressifRuntime.BitstreamFileName).Content;
        var defines = Define().Matches(c).ToDictionary(m => m.Groups["name"].Value, m => m.Groups["value"].Value.Trim());
        Assert.Equal($"(1u << {Position(conf0, "TX_START")})", defines["BITSTREAM_TX_START"]);
        Assert.Equal($"(1u << {Position(conf0, "MEM_RD_RST")})", defines["BITSTREAM_MEM_RD_RST"]);
        Assert.Equal($"(1u << {Position(conf0, "APB_MEM_RST")})", defines["BITSTREAM_APB_MEM_RST"]);
        Assert.Equal($"(1u << {Position(conf0, "MEM_TX_WRAP_EN")})", defines["BITSTREAM_MEM_TX_WRAP_EN"]);
        Assert.Equal($"(1u << {Position(conf0, "IDLE_OUT_EN")})", defines["BITSTREAM_IDLE_OUT_EN"]);
        Assert.Equal($"(((unsigned int)(divider) & 0xffu) << {Position(conf0, "DIV_CNT")})", defines["BITSTREAM_DIV_CNT(divider)"]);
        Assert.Equal($"((unsigned int)(blocks) << {Position(conf0, "MEM_SIZE")})", defines["BITSTREAM_MEM_SIZE(blocks)"]);
        Assert.Equal($"(1u << {Position(conf0, "CONF_UPDATE")})", defines["BITSTREAM_CONF_UPDATE"]);
        Assert.Equal((3ul, 5ul, 7ul, 21ul, 23ul), (Position(conf0, "TX_CONTI_MODE"), Position(conf0, "IDLE_OUT_LV"),
            Position(conf0, "TX_STOP"), Position(conf0, "CARRIER_EN"), Position(conf0, "AFIFO_RST")));

        // the interrupt bits of TX channel n: n, 4 + n, 8 + n, 12 + n
        Assert.Equal((0ul, 4ul, 8ul, 12ul), IntRawPositions(registers, chip));
        Assert.Equal("(1u << (unsigned int)(channel))", defines["BITSTREAM_TX_END(channel)"]);
        Assert.Equal("(1u << (4u + (unsigned int)(channel)))", defines["BITSTREAM_TX_ERR(channel)"]);
        Assert.Equal("(1u << (8u + (unsigned int)(channel)))", defines["BITSTREAM_TX_THR(channel)"]);

        // TX_LIM's TX_LIM, 9 bits from 0; SYS_CONF's APB_FIFO_MASK, MEM_CLK_FORCE_ON, MEM_FORCE_PD, CLK_EN
        Assert.Equal(0ul, Value("RMT_CH0_TX_LIM_TX_LIM" + (chip == "esp32c5" ? "_CH" : "") + "_POS"));
        Assert.Equal(0x1fful, Value("RMT_CH0_TX_LIM_TX_LIM" + (chip == "esp32c5" ? "_CH" : "") + "_MASK"));
        Assert.Equal((0ul, 1ul, 2ul, 31ul), (Value("RMT_SYS_CONF_APB_FIFO_MASK_POS"), Value("RMT_SYS_CONF_MEM_CLK_FORCE_ON_POS"),
            Value("RMT_SYS_CONF_" + (chip == "esp32c5" ? "RMT_" : "") + "MEM_FORCE_PD_POS"), Value("RMT_SYS_CONF_CLK_EN_POS")));

        // the chip's header: its TX channels, signal, CONF0 and RAM
        var chipHeader = Header(header);
        Assert.Contains($"#define ESP_RMT_TX_CHANNELS {channels}\n", chipHeader, StringComparison.Ordinal);
        Assert.Contains($"#define ESP_RMT_SIGNAL0 {signal0}u\n", chipHeader, StringComparison.Ordinal);
        Assert.Contains($"#define ESP_RMT_TX_CONF0_ADDRESS {conf0}_ADDRESS\n", chipHeader, StringComparison.Ordinal);
        Assert.Contains($"#define ESP_RMT_RAM 0x{ram:x8}u\n", chipHeader, StringComparison.Ordinal);
    }

    /// <summary>INT_RAW's TX_END, error, TX_THR_EVENT and TX_LOOP of channel 0, as the chip's SVD names them.</summary>
    private static (ulong, ulong, ulong, ulong) IntRawPositions(string registers, string chip) => chip == "esp32c5"
        ? (Define(registers, "RMT_INT_RAW_CH0_TX_END_INT_RAW_POS"), Define(registers, "RMT_INT_RAW_TX_CH0_ERR_INT_RAW_POS"),
            Define(registers, "RMT_INT_RAW_CH0_TX_THR_EVENT_INT_RAW_POS"), Define(registers, "RMT_INT_RAW_CH0_TX_LOOP_INT_RAW_POS"))
        : (Define(registers, "RMT_INT_RAW_CH_s_TX_END_POS"), Define(registers, "RMT_INT_RAW_CH_s_TX_ERR_POS"),
            Define(registers, "RMT_INT_RAW_CH_s_TX_THR_EVENT_POS"), Define(registers, "RMT_INT_RAW_CH_s_TX_LOOP_POS"));

    /// <summary>A chip header the runtime ships, with "\n" line ends.</summary>
    private static string Header(string fileName) => (fileName switch
    {
        Esp32s3Runtime.ChipHeaderFileName => Esp32s3Runtime.Source(fileName).Content,
        Esp32c3Runtime.ChipHeaderFileName => Esp32c3Runtime.Source(fileName).Content,
        Esp32c5Runtime.ChipHeaderFileName => Esp32c5Runtime.Source(fileName).Content,
        _ => Esp32c6Runtime.Source(fileName).Content,
    }).ReplaceLineEndings("\n");

    /// <summary>
    /// The ticks of a time at the crystal's <paramref name="megahertz"/>, as espressif_bitstream.h's Open works them out: a
    /// 0's high, a 1's high and the bit each rounded on its own (ns * MHz + 500 * divider) / (1000 * divider), at the
    /// smallest divider whose longest part (a 0's low or a 1's high) fits 15 bits; null when a part is no longer than the
    /// RMT's shortest entry (<paramref name="shortest"/> cycles of the crystal: 11, the C5's 12) or the two highs are the
    /// same.
    /// </summary>
    internal static (int Divider, int ZeroHigh, int OneHigh, int Bit)? Ticks(int zeroHigh, int oneHigh, int period, int megahertz,
        int shortest = 11)
    {
        int Of(int ns, int divider) => (ns * megahertz + 500 * divider) / (1000 * divider);
        var divider = 1;
        while ((Of(period, divider) - Of(zeroHigh, divider) > 32767 || Of(oneHigh, divider) > 32767) && divider < 256)
        {
            divider++;
        }

        var (high0, high1, bit) = (Of(zeroHigh, divider), Of(oneHigh, divider), Of(period, divider));
        return high1 <= high0 || bit <= high1 || Math.Min(high0, bit - high1) * divider <= shortest
            ? null : (divider, high0, high1, bit);
    }

    [Theory]
    [InlineData(40, Ws2812Timing.V5, 12, 25, 50, 300.0, 950.0, 625.0, 625.0)]          // the S3, the C3, the C6
    [InlineData(40, Ws2812Timing.Classic, 16, 32, 50, 400.0, 850.0, 800.0, 450.0)]
    [InlineData(48, Ws2812Timing.V5, 14, 30, 60, 291.7, 958.3, 625.0, 625.0)]          // the C5
    [InlineData(48, Ws2812Timing.Classic, 19, 38, 60, 395.8, 854.2, 791.7, 458.3)]
    public void Each_chip_makes_the_timings_times_within_10_ns_every_one_inside_the_tables(int megahertz, Ws2812Timing timing,
        int high0, int high1, int bit, double zeroHigh, double zeroLow, double oneHigh, double oneLow)
    {
        var ticks = Ticks(Ws2812Pin.ZeroHigh(timing), Ws2812Pin.OneHigh(timing), Ws2812Pin.Period(timing), megahertz,
            megahertz == 48 ? 12 : 11);
        Assert.Equal((1, high0, high1, bit), ticks);

        double Ns(int count) => Math.Round(count * 1000.0 / megahertz, 1);
        Assert.Equal((zeroHigh, zeroLow, oneHigh, oneLow), (Ns(high0), Ns(bit - high0), Ns(high1), Ns(bit - high1)));
        Assert.True(Math.Abs(Ns(high0) - Ws2812Pin.ZeroHigh(timing)) <= 10);
        Assert.True(Math.Abs(Ns(high1) - Ws2812Pin.OneHigh(timing)) <= 10);
        Assert.Equal(Ws2812Pin.Period(timing), Ns(bit));

        // the tables each timing is for: at least 35 ns inside each
        Ws2812PinLogicTests.Table[] tables = timing == Ws2812Timing.V5
            ? [Ws2812PinLogicTests.V5, Ws2812PinLogicTests.Sk6812] : [Ws2812PinLogicTests.Earlier];
        Assert.All(tables, table => Assert.True(table.Margin(Ns(high0), Ns(bit - high0), Ns(high1), Ns(bit - high1)) >= 35,
            table.Name));
    }

    [Fact]
    public void A_time_longer_than_an_entry_takes_a_larger_divider_and_too_short_or_too_close_times_none()
    {
        // a 1 ms bit whose 0 is low 900 us: 36000 ticks at 40 MHz, past an entry's 32767, so a divider of 2 (50 ns a tick)
        Assert.Equal((2, 2000, 10000, 20000), Ticks(100_000, 500_000, 1_000_000, 40));
        Assert.Equal((2, 2400, 12000, 24000), Ticks(100_000, 500_000, 1_000_000, 48, 12));
        Assert.Equal((1, 10000, 20000, 40000), Ticks(250_000, 500_000, 1_000_000, 40));      // its parts 30000 ticks at most

        // 275 ns is 11 cycles of the 40 MHz crystal, the RMT's shortest entry: 300 ns (12) is made, 275 is not
        Assert.NotNull(Ticks(300, 625, 1250, 40));
        Assert.Null(Ticks(275, 625, 1250, 40));
        Assert.Null(Ticks(300, 625, 900, 40));                // a 1's low of 275 ns
        Assert.Null(Ticks(300, 310, 1250, 40));               // both highs 12 ticks
        // the C5's 12 cycles of its 48 MHz crystal, 250 ns: 270 ns (13 ticks) is made, 250 (12) is not
        Assert.NotNull(Ticks(270, 625, 1250, 48, 12));
        Assert.Null(Ticks(250, 625, 1250, 48, 12));
    }

    [GeneratedRegex(@"^#define (?<name>BITSTREAM_[A-Z_]+(\([a-z]+\))?) (?<value>.+?)\r?$", RegexOptions.Multiline)]
    private static partial Regex Define();

    /// <summary>A number the header defines: "#define NAME 0x60016020ul" or "#define NAME_POS 12   // ...".</summary>
    private static ulong Define(string header, string name)
    {
        var match = Regex.Match(header, $@"^#define {Regex.Escape(name)} (?<value>0x[0-9a-f]+|\d+)u?l?\b", RegexOptions.Multiline);
        Assert.True(match.Success, $"{name} is not in the header");
        var value = match.Groups["value"].Value;
        return value.StartsWith("0x", StringComparison.Ordinal)
            ? ulong.Parse(value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            : ulong.Parse(value, CultureInfo.InvariantCulture);
    }
}
