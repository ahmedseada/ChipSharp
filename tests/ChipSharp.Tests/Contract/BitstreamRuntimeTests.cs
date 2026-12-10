using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ChipSharp.Abstractions;
using ChipSharp.Chips;
using ChipSharp.Runtime.Esp32;
using ChipSharp.Runtime.Rp2040;
using ChipSharp.Runtime.Rp2350;
using ChipSharp.Targets;
using ChipSharp.Tests.Chips;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Contract;

/// <summary>
/// The bit streams of the hardware contract in the RP2040's and the RP2350's runtimes (rp2040_bitstream.c,
/// rp2350_bitstream.c, on PIO): each runtime ships its file, which defines both functions; and what the C writes is
/// Raspberry Pi's SVDs' (pico-sdk 2.2.0's RP2040.svd and RP2350.svd): every register address it defines by hand, the
/// bits of PIO's CTRL, FSTAT, SM0_EXECCTRL, SM0_SHIFTCTRL and SM0_PINCTRL its macros set, the RESETS bit of PIO0 and the
/// GPIO function of PIO0 and PIO1. The ESP32's (esp32_bitstream.h, on the RMT) is in its PWM file's object, as an ESP
/// image carries the SHA-256 of the whole ELF file, its variables each in a section of their own; and the RMT's registers
/// it counts on are where the SVD has them (chips/svd/esp32.svd, Espressif's): its channels' CONF0, CONF1 and TX_LIM a
/// stride apart, their fields, INT_RAW's TX_END and TX_THR_EVENT bits of each channel, APB_CONF's, and the DPORT bits of
/// its clock and reset.
/// </summary>
public sealed partial class BitstreamRuntimeTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    [Fact]
    public void Each_runtime_ships_its_bit_streams_which_define_both_functions()
    {
        var rp2040 = new Rp2040Runtime().Startup(Targets.Load("pico")).Files;
        var rp2350 = new Rp2350Runtime().Startup(Targets.Load("rp2350-zero")).Files;

        foreach (var (files, name, include) in new[]
        {
            (rp2040, Rp2040Runtime.BitstreamFileName, HardwareContract.HeaderFileName),
            (rp2350, Rp2350Runtime.BitstreamFileName, Rp2350Runtime.ChipHeaderFileName),
        })
        {
            var c = Assert.Single(files, f => f.FileName == name).Content;
            Assert.Equal([$"#include \"{include}\""], Regex.Matches(c, "^#include .*$", RegexOptions.Multiline)
                .Select(m => m.Value.TrimEnd('\r')));
            Assert.Matches(@"\nvoid ChipSharp_Runtime_BitstreamOpen\(", c);
            Assert.Matches(@"\nvoid ChipSharp_Runtime_BitstreamWrite\(", c);
        }
    }

    [Fact]
    public void The_ESP32s_runtime_compiles_its_bit_streams_in_the_PWM_files_object_and_defines_both_functions()
    {
        var files = new Esp32Runtime().Startup(Targets.Load("esp32-devkitc")).Files;

        var streams = Assert.Single(files, f => f.FileName == Esp32Runtime.BitstreamFileName).Content.ReplaceLineEndings("\n");
        Assert.EndsWith(".h", Esp32Runtime.BitstreamFileName, StringComparison.Ordinal);
        Assert.Contains($"#include \"{Esp32Runtime.BitstreamFileName}\"",
            Assert.Single(files, f => f.FileName == Esp32Runtime.PwmFileName).Content, StringComparison.Ordinal);
        Assert.Single(files, f => f.Content.Contains($"#include \"{Esp32Runtime.BitstreamFileName}\"", StringComparison.Ordinal));
        Assert.Matches(@"\nvoid ChipSharp_Runtime_BitstreamOpen\(", streams);
        Assert.Matches(@"\nvoid ChipSharp_Runtime_BitstreamWrite\(", streams);

        // every variable of the file in a section of its own (LLVM merges only variables of one section): the PWM's stay
        // where they were in every program
        var variables = StaticVariable().Matches(streams).Select(m => m.Groups["name"].Value + m.Groups["section"].Value);
        Assert.Equal(["stream_channels STREAM_VARIABLE(channels)", "stream_started STREAM_VARIABLE(started)"], variables);
        Assert.Contains("#define STREAM_VARIABLE(name) __attribute__((section(\".bss.chipsharp_bitstream_\" #name)))", streams,
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_ESP32s_RMT_registers_are_where_the_C_counts_on_them_being()
    {
        var registers = Esp32Runtime.Source(Esp32Runtime.RegistersFileName).Content;
        ulong Value(string name) => Esp32Define(registers, name);

        for (var channel = 0; channel < 8; channel++)
        {
            Assert.Equal(Value("RMT_CH0CONF0_ADDRESS") + 8u * (ulong)channel, Value($"RMT_CH{channel}CONF0_ADDRESS"));
            Assert.Equal(Value("RMT_CH0CONF1_ADDRESS") + 8u * (ulong)channel, Value($"RMT_CH{channel}CONF1_ADDRESS"));
            Assert.Equal(Value("RMT_CH0_TX_LIM_ADDRESS") + 4u * (ulong)channel, Value($"RMT_CH{channel}_TX_LIM_ADDRESS"));
        }

        Assert.Equal(0x3FF5_6020ul, Value("RMT_CH0CONF0_ADDRESS"));
        Assert.Equal((0ul, 24ul, 28ul, 30ul), (Value("RMT_CH0CONF0_DIV_CNT_POS"), Value("RMT_CH0CONF0_MEM_SIZE_POS"),
            Value("RMT_CH0CONF0_CARRIER_EN_POS"), Value("RMT_CH0CONF0_MEM_PD_POS")));
        Assert.Equal((0ul, 3ul, 4ul, 5ul, 16ul, 17ul, 18ul, 19ul), (Value("RMT_CH0CONF1_TX_START_POS"),
            Value("RMT_CH0CONF1_MEM_RD_RST_POS"), Value("RMT_CH0CONF1_APB_MEM_RST_POS"), Value("RMT_CH0CONF1_MEM_OWNER_POS"),
            Value("RMT_CH0CONF1_REF_CNT_RST_POS"), Value("RMT_CH0CONF1_REF_ALWAYS_ON_POS"), Value("RMT_CH0CONF1_IDLE_OUT_LV_POS"),
            Value("RMT_CH0CONF1_IDLE_OUT_EN_POS")));
        Assert.Equal((0x3FF5_60A0ul, 0x3FF5_60ACul, 0x3FF5_60F0ul), (Value("RMT_INT_RAW_ADDRESS"), Value("RMT_INT_CLR_ADDRESS"),
            Value("RMT_APB_CONF_ADDRESS")));
        Assert.Equal((0ul, 1ul), (Value("RMT_APB_CONF_APB_FIFO_MASK_POS"), Value("RMT_APB_CONF_MEM_TX_WRAP_EN_POS")));
        Assert.Equal((9ul, 9ul), (Value("DPORT_PERIP_CLK_EN_RMT_CLK_EN_POS"), Value("DPORT_PERIP_RST_EN_RMT_RST_POS")));

        // INT_RAW's bits of channel n, TX_END 3n (a field array 3 apart) and TX_THR_EVENT 24 + n (1 apart), from the SVD
        // itself: the header has channel 0's only
        var svd = XDocument.Load(Path.Combine(ChipFiles.Folder, "svd", "esp32.svd"));
        var rmt = svd.Descendants("peripheral").Single(p => (string?)p.Element("name") == "RMT");
        var intRaw = rmt.Descendants("register").Single(r => (string?)r.Element("name") == "INT_RAW");
        (int Offset, int Step) Field(string name)
        {
            var field = intRaw.Descendants("field").Single(f => (string?)f.Element("name") == name);
            return ((int)field.Element("bitOffset")!, Convert.ToInt32((string)field.Element("dimIncrement")!, 16));
        }

        Assert.Equal((0, 3), Field("CH%s_TX_END"));
        Assert.Equal((24, 1), Field("CH%s_TX_THR_EVENT"));
        var c = Esp32Runtime.Source(Esp32Runtime.BitstreamFileName).Content;
        Assert.Contains("#define STREAM_END(ch) (1u << (3u * (unsigned int)(ch)))", c, StringComparison.Ordinal);
        Assert.Contains("#define STREAM_THRESHOLD(ch) (1u << (24u + (unsigned int)(ch)))", c, StringComparison.Ordinal);

        // the RAM, 0x800 after the registers (not in the SVD: TRM v5.9, 30.2.2), and channel 0's output signal
        // (gpio_sig_map.h's RMT_SIG_OUT0_IDX, as the board files' comments say)
        Assert.Equal(0x3FF5_6800ul, Value("RMT_CH0DATA_ADDRESS") + 0x800);
        Assert.Contains("#define STREAM_RAM 0x3ff56800u", c, StringComparison.Ordinal);
        Assert.Contains("#define STREAM_SIGNAL0 87u", c, StringComparison.Ordinal);
    }

    /// <summary>A number a header defines: <c>#define NAME 0x3ff56020ul</c>.</summary>
    private static ulong Esp32Define(string header, string name)
    {
        var match = Regex.Match(header, $@"^#define {Regex.Escape(name)} (?<value>0x[0-9a-f]+|\d+)u?l?\b", RegexOptions.Multiline);
        Assert.True(match.Success, $"{name} is not in the header");
        var value = match.Groups["value"].Value;
        return value.StartsWith("0x", StringComparison.Ordinal)
            ? ulong.Parse(value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            : ulong.Parse(value, CultureInfo.InvariantCulture);
    }

    /// <summary>A file-scope static variable of a C file: its name and what follows it (its section's macro).</summary>
    [GeneratedRegex(@"^static (?!inline)[\w ]+? \**(?<name>\w+)(\[\w+\])?(?<section> \w+\(\w+\))?( = [^;\n]*)?;", RegexOptions.Multiline)]
    private static partial Regex StaticVariable();

    [GeneratedRegex(@"^#define (?<name>[A-Z][A-Z0-9_]*) 0x(?<value>[0-9a-f]+)u\r?$", RegexOptions.Multiline)]
    private static partial Regex Address();

    [GeneratedRegex(@"^#define (?<name>[A-Z][A-Z0-9_]*(\([a-z, ]+\))?) (?<value>.+?)\r?$", RegexOptions.Multiline)]
    private static partial Regex Define();

    [Theory]
    [InlineData("RP2040.svd", "ChipSharp.Runtime.Rp2040", "rp2040_bitstream.c", 10)]
    [InlineData("RP2350.svd", "ChipSharp.Runtime.Rp2350", "rp2350_bitstream.c", 11)]
    public void What_the_C_writes_is_the_SVDs(string svd, string project, string file, int resetBit)
    {
        var chip = Svd.Read(Path.Combine(ChipFiles.Folder, "svd", svd));
        var c = File.ReadAllText(Path.Combine(Repository.Root, "src", project, file));

        // every address the file defines that the SVD names is the SVD's
        var checkedNames = new List<string>();
        foreach (Match match in Address().Matches(c))
        {
            if (chip.Register(match.Groups["name"].Value) is { } register)
            {
                Assert.True(register.Address == ulong.Parse(match.Groups["value"].Value, NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture), $"{file}: {match.Value.Trim()}, but the SVD says 0x{register.Address:x}");
                checkedNames.Add(register.FullName);
            }
        }

        Assert.Superset(new HashSet<string>
            {
                "PIO0_CTRL", "PIO0_FSTAT", "PIO0_FDEBUG", "PIO0_TXF0", "PIO0_INSTR_MEM0", "PIO0_SM0_CLKDIV",
                "PIO0_SM0_EXECCTRL", "PIO0_SM0_SHIFTCTRL", "PIO0_SM0_INSTR", "PIO0_SM0_PINCTRL", "PIO0_SM1_CLKDIV", "PIO1_CTRL",
            },
            checkedNames.ToHashSet());
        Assert.Equal(0x502000e0UL - 0x502000c8UL, chip.Register("PIO0_SM1_CLKDIV")!.Address - chip.Register("PIO0_SM0_CLKDIV")!.Address);
        Assert.Equal(chip.Register("PIO0_TXF0")!.Address + 4, chip.Register("PIO0_TXF1")!.Address);

        // the bits the macros set, by the SVD's fields
        int Bit(string register, string field) => chip.Register(register)!.Fields.Single(f => f.Name == field).Offset;
        var defines = Define().Matches(c).ToDictionary(m => m.Groups["name"].Value, m => m.Groups["value"].Value);
        Assert.Equal($"(1u << (sm))", defines["CTRL_SM_ENABLE(sm)"]);
        Assert.Equal(0, Bit("PIO0_CTRL", "SM_ENABLE"));
        Assert.Equal($"(1u << ({Bit("PIO0_CTRL", "SM_RESTART")} + (sm)))", defines["CTRL_SM_RESTART(sm)"]);
        Assert.Equal($"(1u << ({Bit("PIO0_CTRL", "CLKDIV_RESTART")} + (sm)))", defines["CTRL_CLKDIV_RESTART(sm)"]);
        Assert.Equal($"(1u << ({Bit("PIO0_FSTAT", "TXFULL")} + (sm)))", defines["FSTAT_TXFULL(sm)"]);
        Assert.Equal($"(1u << ({Bit("PIO0_FSTAT", "TXEMPTY")} + (sm)))", defines["FSTAT_TXEMPTY(sm)"]);
        Assert.Equal((0, 8, 16, 24), (Bit("PIO0_FDEBUG", "RXSTALL"), Bit("PIO0_FDEBUG", "RXUNDER"), Bit("PIO0_FDEBUG", "TXOVER"),
            Bit("PIO0_FDEBUG", "TXSTALL")));
        Assert.Equal("(0x01010101u << (sm))", defines["FDEBUG_ALL(sm)"]);
        Assert.Equal($"(((unsigned int)(top) << {Bit("PIO0_SM0_EXECCTRL", "WRAP_TOP")}) | ((unsigned int)(bottom) << " +
            $"{Bit("PIO0_SM0_EXECCTRL", "WRAP_BOTTOM")}))", defines["EXECCTRL_WRAP(top, bottom)"]);
        Assert.Equal($"((1u << {Bit("PIO0_SM0_SHIFTCTRL", "FJOIN_TX")}) | (8u << {Bit("PIO0_SM0_SHIFTCTRL", "PULL_THRESH")}) | " +
            $"(1u << {Bit("PIO0_SM0_SHIFTCTRL", "IN_SHIFTDIR")}) | (1u << {Bit("PIO0_SM0_SHIFTCTRL", "AUTOPULL")}))",
            defines["SHIFTCTRL_STREAM"]);
        Assert.Equal(19, Bit("PIO0_SM0_SHIFTCTRL", "OUT_SHIFTDIR")); // left (0) by leaving it out
        Assert.Equal($"((1u << {Bit("PIO0_SM0_PINCTRL", "SIDESET_COUNT")}) | (1u << {Bit("PIO0_SM0_PINCTRL", "SET_COUNT")}) | " +
            $"((unsigned int)(pin) << {Bit("PIO0_SM0_PINCTRL", "SIDESET_BASE")}) | ((unsigned int)(pin) << " +
            $"{Bit("PIO0_SM0_PINCTRL", "SET_BASE")}))", defines["PINCTRL_STREAM(pin)"]);
        Assert.Equal(16, Bit("PIO0_SM0_CLKDIV", "INT"));

        // RESETS: PIO0's bit, and PIO1's the next; GPIO 16's functions 6 and 7, PIO0's and PIO1's (every GPIO's alike)
        Assert.Equal((resetBit, resetBit + 1), (Bit("RESETS_RESET", "PIO0"), Bit("RESETS_RESET", "PIO1")));
        Assert.Equal($"{resetBit}u", defines["RESET_PIO0_BIT"]);
        var functions = chip.Register("IO_BANK0_GPIO16_CTRL")!.Fields.Single(f => f.Name == "FUNCSEL").Values;
        Assert.Equal((6UL, 7UL), (functions.Single(v => v.Name == "pio0_16").Value, functions.Single(v => v.Name == "pio1_16").Value));
        Assert.Equal("6u", defines["FUNCTION_PIO0"]);
    }
}
