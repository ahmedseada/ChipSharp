using System.Globalization;
using System.Text.Json.Nodes;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Devices;
using ChipSharp.Tests.Padauk;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// chipsim's Padauk chip in a programmer's socket (--padauk, src/ChipSharp.Simulators/Devices/PadaukSocket.cs, for the
/// ESP32 that runs PdkSharp's firmware): its option as PdkSharp's ESP32 check gives it, the errors word for word with the
/// ESP32's pins in the example, and its chips: tools/rp2040-sim/devices/padauk-chips.json, the one table rp2040-sim's
/// socket reads too, which chipsim carries, and each a match for ChipSharp's own Padauk boards (the core's word, the
/// program's words below the ones easypdkprog leaves alone, the factory trim where the board calls one). What the chip
/// does in the socket (its id to a key, reads, writes and erases at their voltages) is run by PdkSharp's emulator checks,
/// with its firmware.
/// </summary>
public sealed class ChipsimPadaukSocketTests
{
    /// <summary>PdkSharp's classic ESP32 (tools\emulator-check.ps1): its pins, the DACs through their stages, the +15 V switch, ADC1.</summary>
    private const string Esp32 = "pa3=GPIO18,pa6=GPIO19,pa4=GPIO21,vdd=GPIO26x2,vpp=GPIO25x3.941,boost=GPIO27," +
        "vdd-sense=GPIO34/6-0.142,vpp-sense=GPIO35/6-0.142";

    [Fact]
    public void The_ESP32s_option_puts_the_chip_on_its_pins_with_its_supplies_stages_and_senses()
    {
        var option = PadaukSocket.Parse("pfs154," + Esp32);

        Assert.Equal("PFS154", option.Chip!.Name);
        Assert.Equal(("GPIO18", "GPIO19", "GPIO21", "GPIO27"), (option.Pa3, option.Pa6, option.Pa4, option.Boost));
        Assert.Equal(new PadaukSupply("GPIO26", 2, null), option.Vdd);
        Assert.Equal(new PadaukSupply("GPIO25", 3.941, null), option.Vpp);
        Assert.Equal(new PadaukSense("GPIO34", 6, 0.142), option.VddSense);
        Assert.Equal(new PadaukSense("GPIO35", 6, 0.142), option.VppSense);
        Assert.Equal(0.47, option.RcMilliseconds);
        Assert.Null(option.File);
        // an empty socket; fixed supplies; a file that keeps the chip's memory; the names in any case
        var empty = PadaukSocket.Parse("EMPTY,pa3=gpio18,pa6=GPIO19,vdd=5V,vpp=8.5V,rc=0,file=chip.bin");
        Assert.Null(empty.Chip);
        Assert.Equal(("GPIO18", null, "chip.bin", 0.0), (empty.Pa3, empty.Pa4, empty.File, empty.RcMilliseconds));
        Assert.Equal(new PadaukSupply(null, 1, 5), empty.Vdd);
        Assert.Equal(new PadaukSupply(null, 1, 8.5), empty.Vpp);
        // a flash chip needs no PA4
        Assert.Null(PadaukSocket.Parse("pfs173,pa3=GPIO18,pa6=GPIO19,vdd=GPIO26x2,vpp=GPIO25x3.941").Pa4);
        // and the whole option through chipsim's own
        var parsed = SimulationOptions.Parse("esp32", ["image.bin", "--padauk", "pms150c," + Esp32]);
        Assert.Equal("PMS150C", parsed.Padauk!.Chip!.Name);
    }

    [Theory]
    [InlineData("pms150c,pa3=GPIO18,pa6=GPIO19,vdd=GPIO26x2,vpp=GPIO25x3.941", "needs pa4 for an OTP chip (PMS150C)")]
    [InlineData("pms171b,pa3=GPIO18,pa6=GPIO19,vdd=GPIO26x2,vpp=GPIO25x3.941", "needs pa4 for an OTP chip (PMS171B)")]
    [InlineData("pfs999,pa3=GPIO18", "takes a chip first")]
    [InlineData("pfs154,pa3=GPIO18,vdd=GPIO26x2,vpp=GPIO25x3.941", "needs pa3, pa6, vdd and vpp")]
    [InlineData("pfs154,pa3", "takes key=value after the chip ('pa3')")]
    [InlineData("pfs154,pa3=GPIO18,pa6=GPIO19,vdd=GPIO26x2,vpp=GPIO25x3.941,speed=4", "has no key 'speed'")]
    [InlineData("pfs154,pa3=18,pa6=GPIO19,vdd=GPIO26x2,vpp=GPIO25x3.941", "has no pin '18' for pa3")]
    [InlineData("pfs154,pa3=GPIO18,pa6=GPIO19,vdd=GPIO26,vpp=GPIO25x3.941", "takes vdd=<pin>x<gain> or vdd=<volts>V ('GPIO26')")]
    [InlineData("pfs154,pa3=GPIO18,pa6=GPIO19,vdd=GPIO26x2,vpp=GPIO25x3.941,rc=200", "takes rc=<milliseconds> from 0 to 100 ('200')")]
    [InlineData("pfs154,pa3=GPIO18,pa6=GPIO19,vdd=GPIO26x2,vpp=GPIO25x3.941,vdd-sense=GPIO34", "takes vdd-sense=<analog input, e.g. GPIO34>/<divider>[-<volts>] ('GPIO34')")]
    public void A_padauk_option_not_shaped_so_says_what_it_takes_with_the_ESP32s_pins(string value, string why)
    {
        var error = Assert.Throws<UsageException>(() => PadaukSocket.Parse(value));

        Assert.Equal($"--padauk {why}, e.g. pfs154,pa3=GPIO18,pa6=GPIO19,pa4=GPIO21,vdd=GPIO26x2,vpp=GPIO25x3.941,boost=GPIO27," +
            $"vdd-sense=GPIO34/6-0.142,vpp-sense=GPIO35/6-0.142 (the chips: {string.Join(", ", PadaukSocket.Chips.Keys)}, empty), " +
            $"not '{value}'.", error.Message);
    }

    /// <summary>
    /// chipsim's chips are padauk-chips.json's, every one, by its lower-case name (the PFS122 as the PFS172, 'like'), with the
    /// ids, kinds and words easypdkprog 1.3 has (fpdkicdata.c): the flash chips' and the OTP chips'.
    /// </summary>
    [Fact]
    public void Chipsims_socket_has_every_chip_of_the_table_rp2040_sim_reads()
    {
        var table = JsonNode.Parse(File.ReadAllText(Path.Combine(Repository.Root, "tools", "rp2040-sim", "devices", "padauk-chips.json")))!;
        var names = table["chips"]!.AsArray().Select(chip => chip!["name"]!.GetValue<string>().ToLowerInvariant()).ToList();

        Assert.Equal(names, PadaukSocket.Chips.Keys);
        Assert.Contains("pfs154", names);
        Assert.Equal((0xAA1, "FLASH_1", 14, 2048), Facts("pfs154"));
        Assert.Equal((0xEA2, "FLASH_1", 15, 3072), Facts("pfs173"));
        Assert.Equal((0xCA6, "FLASH_2", 14, 2048), Facts("pfs172"));
        Assert.Equal(Facts("pfs172"), Facts("pfs122"));
        Assert.Equal("PFS122", PadaukSocket.Chips["pfs122"].Name);
        Assert.Equal((0xA16, "OTP1_2", 13, 1024), Facts("pms150c"));
        Assert.Equal((0xE06, "OTP1_2", 14, 2048), Facts("pms154c"));

        static (int Id, string Kind, int DataBits, int Words) Facts(string name) =>
            (PadaukSocket.Chips[name].Id, PadaukSocket.Chips[name].Kind, PadaukSocket.Chips[name].DataBits, PadaukSocket.Chips[name].Words);
    }

    /// <summary>
    /// The PMS150G in the socket (wave 3): OTP1_2 with its id 0x639 (a probe reads it as 0x18e40: two 16-bit words of
    /// 13-bit words, 6 bits up), 13-bit words, 1K of them, the words from 0x3F5 left alone, its write at VDD 6.6 V (a write
    /// at 6.0 V is not taken: within 5 % or 0.2 V of it), and its words scrambled on the lines: bits 0 and 11, 2 and 6, 4
    /// and 9 swapped in words 0-31 of each 64, which a write's word and a read's undo (the socket keeps the program's words,
    /// what file= holds).
    /// </summary>
    [Fact]
    public void The_PMS150G_is_in_the_socket_with_its_id_its_write_at_6_6_V_and_its_words_scrambled_on_the_lines()
    {
        var chip = PadaukSocket.Chips["pms150g"];

        Assert.Equal(("PMS150G", 0x639, "OTP1_2", 13, 1024, 0x3F5), (chip.Name, chip.Id, chip.Kind, chip.DataBits, chip.Words, chip.ExcludedStart));
        Assert.Equal((6.6, 6.5), chip.Volts["write"]);
        Assert.Equal((2.0, 2.0), chip.Volts["read"]);
        Assert.Equal(0x18E40, chip.Id << (2 * (16 - chip.DataBits)));
        var scramble = chip.Scramble!;
        Assert.Equal((32, 64), (scramble.Length, scramble.Period));
        Assert.Equal(0x0800, scramble.ToChip(0, 0x0001));
        Assert.Equal(0x0041, scramble.ToChip(31, 0x0804));
        Assert.Equal(0x0804, scramble.ToChip(32, 0x0804));        // words 32-63 as they are
        Assert.Equal(0x0041, scramble.ToChip(64, 0x0804));        // and moved again from 64
        Assert.Equal(0x1FFF, scramble.ToChip(5, 0x1FFF));         // a blank word stays blank
        Assert.All(Enumerable.Range(0, 0x2000), word => Assert.Equal(word, scramble.FromChip(7, scramble.ToChip(7, word))));
        Assert.All(PadaukSocket.Chips.Values.Where(other => other.Name != "PMS150G"), other => Assert.Null(other.Scramble));
    }

    /// <summary>
    /// Every Padauk chip ChipSharp has a board for is a chip the socket has, a flash chip for a PFS and an OTP chip for a PMS,
    /// with its core's word (13, 14 or 15 bits), the program's words below the ones easypdkprog leaves alone, and the
    /// factory's IHRC trim, where the board calls one, among the factory's words the socket's chip holds.
    /// </summary>
    [Theory]
    [MemberData(nameof(PadaukBoards.Chips), MemberType = typeof(PadaukBoards))]
    public void Every_Padauk_chip_with_a_board_is_in_the_socket_as_its_board_has_it(string chipName, string board)
    {
        var target = PadaukBoards.Targets.Load(board);
        var chip = PadaukSocket.Chips[chipName];

        Assert.Equal(chipName.StartsWith("pfs", StringComparison.Ordinal), chip.Kind.StartsWith("FLASH", StringComparison.Ordinal));
        Assert.Equal(int.Parse(target.Setting("pdk.core")!, CultureInfo.InvariantCulture), chip.DataBits);
        Assert.InRange((int)(target.Memory["program"].End / 2), 1, chip.ExcludedStart);
        Assert.InRange(chip.ExcludedStart, 1, chip.Words);
        if (PadaukRuntime.FactoryIhrcTrim(target) is { } trim)
        {
            Assert.Contains(trim, chip.FactoryWords.Keys);
        }
    }
}
