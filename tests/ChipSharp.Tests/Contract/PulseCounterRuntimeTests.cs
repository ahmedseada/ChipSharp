using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Runtime.Esp32;
using ChipSharp.Targets;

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
