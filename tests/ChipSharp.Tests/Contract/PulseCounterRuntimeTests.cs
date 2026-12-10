using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Chips;
using ChipSharp.Runtime.Esp32;
using ChipSharp.Runtime.Esp32c3;
using ChipSharp.Runtime.Esp32c5;
using ChipSharp.Runtime.Esp32c6;
using ChipSharp.Runtime.Esp32s3;
using ChipSharp.Runtime.Espressif;
using ChipSharp.Runtime.Rp2040;
using ChipSharp.Runtime.Rp2350;
using ChipSharp.Targets;
using ChipSharp.Tests.Chips;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Contract;

/// <summary>
/// The pulse counters of the hardware contract in the chips' runtimes: each ships them where its programs that never
/// count stay as they were (the ESP32: in its PWM file's object, as an ESP image carries the SHA-256 of the whole ELF
/// file), every function of the section defined; and the registers' layout the C counts on (a unit's registers apart by
/// a stride, CTRL's bits by unit, CONF0's fields) is the SVD's, as ChipSharp.Chips writes it into the chip's header.
/// </summary>
public sealed partial class PulseCounterRuntimeTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly string[] Functions =
    [
        "void ChipSharp_Runtime_PulseCounterOpen(", "chipsharp_u32 ChipSharp_Runtime_PulseCounterRead(",
        "void ChipSharp_Runtime_PulseCounterClear(", "chipsharp_i32 ChipSharp_Runtime_PulseCounterMeasure(",
        "chipsharp_i32 ChipSharp_Runtime_PulseCounterGate(", "void ChipSharp_Runtime_PulseCounterClose(",
    ];

    [Fact]
    public void The_ESP32s_runtime_compiles_its_pulse_counters_in_the_PWM_files_object_and_defines_them_all()
    {
        var files = new Esp32Runtime().Startup(Targets.Load("esp32-devkitc")).Files;

        var counters = Assert.Single(files, f => f.FileName == Esp32Runtime.PulseCounterFileName).Content;
        Assert.EndsWith(".h", Esp32Runtime.PulseCounterFileName, StringComparison.Ordinal);
        Assert.Contains($"#include \"{Esp32Runtime.PulseCounterFileName}\"",
            Assert.Single(files, f => f.FileName == Esp32Runtime.PwmFileName).Content, StringComparison.Ordinal);
        Assert.Single(files, f => f.Content.Contains($"#include \"{Esp32Runtime.PulseCounterFileName}\"", StringComparison.Ordinal));
        Assert.All(Functions, function => Assert.Contains("\n" + function, counters.ReplaceLineEndings("\n"),
            StringComparison.Ordinal));
    }

    [Fact]
    public void The_ESP32s_PCNT_registers_are_where_the_C_counts_on_them_being()
    {
        var registers = Esp32Runtime.Source(Esp32Runtime.RegistersFileName).Content;
        ulong Value(string name) => Define(registers, name);

        for (var unit = 0; unit < 8; unit++)
        {
            Assert.Equal(Value("PCNT_U0_CONF0_ADDRESS") + 0xCu * (ulong)unit, Value($"PCNT_U{unit}_CONF0_ADDRESS"));
            Assert.Equal(Value("PCNT_U0_CONF1_ADDRESS") + 0xCu * (ulong)unit, Value($"PCNT_U{unit}_CONF1_ADDRESS"));
            Assert.Equal(Value("PCNT_U0_CONF2_ADDRESS") + 0xCu * (ulong)unit, Value($"PCNT_U{unit}_CONF2_ADDRESS"));
            Assert.Equal(Value("PCNT_U0_CNT_ADDRESS") + 4u * (ulong)unit, Value($"PCNT_U{unit}_CNT_ADDRESS"));
            Assert.Equal(2ul * (ulong)unit, Value($"PCNT_CTRL_CNT_RST_U{unit}_POS"));
            Assert.Equal(2ul * (ulong)unit + 1, Value($"PCNT_CTRL_CNT_PAUSE_U{unit}_POS"));
        }

        Assert.Equal(0x3FF5_7000ul, Value("PCNT_U0_CONF0_ADDRESS"));
        Assert.Equal(16ul, Value("PCNT_CTRL_CLK_EN_POS"));
        Assert.Equal((10ul, 12ul, 16ul, 18ul), (Value("PCNT_U0_CONF0_FILTER_EN_POS"), Value("PCNT_U0_CONF0_THR_H_LIM_EN_POS"),
            Value("PCNT_U0_CONF0_CH0_NEG_MODE_POS"), Value("PCNT_U0_CONF0_CH0_POS_MODE_POS")));
        Assert.Equal(0x400ul, Value("DPORT_PERIP_CLK_EN_PCNT_CLK_EN_MASK"));
    }

    [Fact]
    public void The_S3_and_the_C6_compile_the_shared_pulse_counters_in_the_PWM_files_object_and_the_C3_and_the_C5_none()
    {
        var shared = EspressifRuntime.Source(EspressifRuntime.PulseCounterFileName).Content.ReplaceLineEndings("\n");
        Assert.All(Functions, function => Assert.Contains("\n" + function, shared, StringComparison.Ordinal));
        Assert.Contains($"#ifdef ESP_PCNT_UNITS\n#include \"{EspressifRuntime.PulseCounterFileName}\"\n#endif",
            EspressifRuntime.Source(EspressifRuntime.PwmFileName).Content.ReplaceLineEndings("\n"), StringComparison.Ordinal);

        foreach (var (files, header, counts) in new[]
        {
            (new Esp32s3Runtime().Startup(Targets.Load("esp32s3-devkitc")).Files, Esp32s3Runtime.ChipHeaderFileName, true),
            (new Esp32c6Runtime().Startup(Targets.Load("esp32c6-supermini")).Files, Esp32c6Runtime.ChipHeaderFileName, true),
            (new Esp32c3Runtime().Startup(Targets.Load("esp32c3-supermini")).Files, Esp32c3Runtime.ChipHeaderFileName, false),
            (new Esp32c5Runtime().Startup(Targets.Load("esp32c5-devkitc")).Files, Esp32c5Runtime.ChipHeaderFileName, false),
        })
        {
            var chip = Assert.Single(files, f => f.FileName == header).Content;
            Assert.Equal(counts, chip.Contains("#define ESP_PCNT_UNITS 4", StringComparison.Ordinal));
            Assert.Equal(counts, files.Any(f => f.FileName == EspressifRuntime.PulseCounterFileName));
            Assert.DoesNotContain(files, f => f.FileName.EndsWith("pulse_counter.c", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("esp32s3", 0x6001_7000UL)]
    [InlineData("esp32c6", 0x6001_2000UL)]
    public void The_S3s_and_the_C6s_PCNT_registers_are_where_the_shared_C_counts_on_them_being(string chip, ulong pcnt)
    {
        var registers = File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Chips", "Generated",
            chip + "_registers.h"));
        ulong Value(string name) => Define(registers, name);

        Assert.Equal(pcnt, Value("PCNT_U0_CONF0_ADDRESS"));
        for (var unit = 0; unit < 4; unit++)
        {
            Assert.Equal(pcnt + 0xCu * (ulong)unit, Value($"PCNT_U{unit}_CONF0_ADDRESS"));
            Assert.Equal(pcnt + 0xCu * (ulong)unit + 8, Value($"PCNT_U{unit}_CONF2_ADDRESS"));
            Assert.Equal(Value("PCNT_U0_CNT_ADDRESS") + 4u * (ulong)unit, Value($"PCNT_U{unit}_CNT_ADDRESS"));
            Assert.Equal(2ul * (ulong)unit, Value($"PCNT_CTRL_CNT_RST_U{unit}_POS"));
            Assert.Equal(2ul * (ulong)unit + 1, Value($"PCNT_CTRL_CNT_PAUSE_U{unit}_POS"));
        }

        Assert.Equal((pcnt + 0x30, pcnt + 0x40, pcnt + 0x60), (Value("PCNT_U0_CNT_ADDRESS"), Value("PCNT_INT_RAW_ADDRESS"),
            Value("PCNT_CTRL_ADDRESS")));
        Assert.Equal(16ul, Value("PCNT_CTRL_CLK_EN_POS"));
        Assert.Equal((12ul, 16ul, 18ul), (Value("PCNT_U0_CONF0_THR_H_LIM_EN_POS"), Value("PCNT_U0_CONF0_CH0_NEG_MODE_POS"),
            Value("PCNT_U0_CONF0_CH0_POS_MODE_POS")));
    }

    [Fact]
    public void The_RP2040s_and_the_RP2350s_runtimes_ship_their_pulse_counters_which_define_them_all()
    {
        foreach (var (files, name) in new[]
        {
            (new Rp2040Runtime().Startup(Targets.Load("pico")).Files, Rp2040Runtime.PulseCounterFileName),
            (new Rp2350Runtime().Startup(Targets.Load("rp2350-zero")).Files, Rp2350Runtime.PulseCounterFileName),
        })
        {
            var c = Assert.Single(files, f => f.FileName == name).Content.ReplaceLineEndings("\n");
            Assert.All(Functions, function => Assert.Contains("\n" + function
                .Replace("chipsharp_u32 ", "unsigned int ", StringComparison.Ordinal)
                .Replace("chipsharp_i32 ", "int ", StringComparison.Ordinal), c, StringComparison.Ordinal));
        }
    }

    [GeneratedRegex(@"^#define (?<name>[A-Z][A-Z0-9_]*) 0x(?<value>[0-9a-f]+)u\r?$", RegexOptions.Multiline)]
    private static partial Regex Address();

    [Theory]
    [InlineData("RP2040.svd", "ChipSharp.Runtime.Rp2040", "rp2040_pulse_counter.c", "PIO1", 11, 7)]
    [InlineData("RP2350.svd", "ChipSharp.Runtime.Rp2350", "rp2350_pulse_counter.c", "PIO2", 13, 8)]
    public void What_the_RP2_C_writes_is_the_SVDs(string svd, string project, string file, string pio, int resetBit,
        int function)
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
                $"{pio}_CTRL", $"{pio}_FSTAT", $"{pio}_FDEBUG", $"{pio}_TXF0", $"{pio}_RXF0", $"{pio}_INSTR_MEM0",
                $"{pio}_SM0_CLKDIV", $"{pio}_SM0_EXECCTRL", $"{pio}_SM0_SHIFTCTRL", $"{pio}_SM0_INSTR", $"{pio}_SM0_PINCTRL",
            },
            checkedNames.ToHashSet());
        Assert.Equal(0x18UL, chip.Register($"{pio}_SM1_CLKDIV")!.Address - chip.Register($"{pio}_SM0_CLKDIV")!.Address);
        Assert.Equal(chip.Register($"{pio}_RXF0")!.Address + 4, chip.Register($"{pio}_RXF1")!.Address);
        Assert.Equal(chip.Register($"{pio}_TXF0")!.Address + 4, chip.Register($"{pio}_TXF1")!.Address);

        // the bits the macros set, by the SVD's fields
        int Bit(string register, string field) => chip.Register($"{pio}_{register}")!.Fields.Single(f => f.Name == field).Offset;
        Assert.Equal((0, 4, 8), (Bit("CTRL", "SM_ENABLE"), Bit("CTRL", "SM_RESTART"), Bit("CTRL", "CLKDIV_RESTART")));
        Assert.Equal(8, Bit("FSTAT", "RXEMPTY"));
        Assert.Equal((12, 7), (Bit("SM0_EXECCTRL", "WRAP_TOP"), Bit("SM0_EXECCTRL", "WRAP_BOTTOM")));
        Assert.Equal((16, 18, 19, 20, 31), (Bit("SM0_SHIFTCTRL", "AUTOPUSH"), Bit("SM0_SHIFTCTRL", "IN_SHIFTDIR"),
            Bit("SM0_SHIFTCTRL", "OUT_SHIFTDIR"), Bit("SM0_SHIFTCTRL", "PUSH_THRESH"), Bit("SM0_SHIFTCTRL", "FJOIN_RX")));
        Assert.Equal((26, 15, 5), (Bit("SM0_PINCTRL", "SET_COUNT"), Bit("SM0_PINCTRL", "IN_BASE"), Bit("SM0_PINCTRL", "SET_BASE")));
        Assert.Equal(16, Bit("SM0_CLKDIV", "INT"));

        // RESETS: the PIO's bit; GPIO 16's function the PIO's (every GPIO's alike)
        Assert.Equal(resetBit, chip.Register("RESETS_RESET")!.Fields.Single(f => f.Name == pio).Offset);
        Assert.Contains($"(1u << {resetBit})", c, StringComparison.Ordinal);
        var functions = chip.Register("IO_BANK0_GPIO16_CTRL")!.Fields.Single(f => f.Name == "FUNCSEL").Values;
        Assert.Equal((ulong)function, functions.Single(v => v.Name == $"{pio.ToLowerInvariant()}_16").Value);
        Assert.Contains($"#define FUNCTION_{pio} {function}u", c, StringComparison.Ordinal);
    }

    /// <summary>A number the header defines: "#define NAME 0x3ff57000ul" or "#define NAME_POS 12   // ...".</summary>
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
