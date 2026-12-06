using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Chips;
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
/// GPIO function of PIO0 and PIO1.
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
