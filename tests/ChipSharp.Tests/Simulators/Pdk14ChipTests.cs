using ChipSharp.Simulators;
using ChipSharp.Simulators.Pdk14;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// chipsim's PDK14 chip as its model says (<see cref="Pdk14ChipModel"/>), on programs of a few words written here: the
/// PFS154 is chipsim's "pfs154"; a chip with less program memory has the words past it blank and refuses an image that
/// goes there; a chip without TM3 keeps its addresses as bytes and drives no pin from them; a chip with ROP (the code
/// options) runs with 0 there and stops at anything else. No such chip ships yet: the model here is the PFS154's with
/// those changed, as the PMS152's (1280 words, 80 bytes, no TM3, ROP at 0x3a) will be.
/// </summary>
public sealed class Pdk14ChipTests : IDisposable
{
    /// <summary>The PFS154's model with the PMS152's differences that matter here.</summary>
    private static readonly Pdk14ChipModel Small = Pdk14Models.Pfs154 with
    {
        Name = "SMALL",
        RomWords = 1280,
        RamBytes = 80,
        IhrcTrimWord = null,
        BandgapTrimWord = null,
        IoRegisters = Pdk14Models.Pfs154.IoRegisters.Where(register => !register.Key.StartsWith("tm3", StringComparison.Ordinal))
            .Append(KeyValuePair.Create("rop", 0x3a)).ToDictionary(),
        InterruptBits = Pdk14Models.Pfs154.InterruptBits.Where(bit => bit.Key != "tm3").ToDictionary(),
    };

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void Chipsims_pfs154_is_the_PDK14_chip_of_the_PFS154s_model_with_its_factory_trims()
    {
        Directory.CreateDirectory(_scratch);
        var stop = Path.Combine(_scratch, "stop.ihx");
        File.WriteAllText(stop, ":02000000760088\n:00000001FF\n"); // stopsys at word 0

        var chip = Assert.IsType<Pdk14Chip>(Simulation.Chips["pfs154"](stop));

        Assert.Same(Pdk14Models.Pfs154, chip.Model);
        Assert.Equal("PFS154", chip.Name);
        Assert.Equal(128, chip.Ram.Length);
        Assert.Equal(0x0200 | Pdk14Models.Pfs154.FactoryTrim, chip.Cpu.Rom[0x7ED]); // ret k
        Assert.Equal(0x0200 | Pdk14Models.Pfs154.FactoryTrim, chip.Cpu.Rom[0x7EE]);
    }

    [Fact]
    public void A_chip_with_less_program_memory_has_the_words_past_it_blank_and_no_factory_trims()
    {
        // goto 0x500, the first word past 1280; the image fills it, but the chip has no such word
        var image = Words((0x000, 0x3500), (0x500, 0x0076));

        var small = Run(Small, image);
        var pfs154 = Run(Pdk14Models.Pfs154, image);

        Assert.True(small.Failed, small.StopReason);
        Assert.Equal("the program ran into program memory the image does not fill, at pc 0x0a00 (word 0x500)",
            small.StopReason);
        Assert.Equal(80, small.Ram.Length);
        Assert.Equal(0x3FFF, small.Cpu.Rom[0x7ED]);
        Assert.False(pfs154.Failed, pfs154.StopReason); // the PFS154 has the word: stopsys
    }

    [Fact]
    public void An_image_past_the_chips_program_memory_is_refused()
    {
        Directory.CreateDirectory(_scratch);
        var path = Path.Combine(_scratch, "past.ihx");
        File.WriteAllText(path, ":020A000076007E\n:00000001FF\n"); // stopsys at word 0x500

        var error = Assert.Throws<ImageException>(() => Pdk14Chip.Load(Small, path));

        Assert.Contains("outside the SMALL's 1280 words of program memory (byte addresses) (0x0000-0x09ff)", error.Message,
            StringComparison.Ordinal);
        Assert.Equal(0x0076, Pdk14Chip.Load(Pdk14Models.Pfs154, path).Cpu.Rom[0x500]);
    }

    [Fact]
    public void Without_TM3_its_addresses_are_bytes_kept_and_drive_no_pin()
    {
        // CLKMD IHRC / 8; PBC all outputs; TM3B 0x80, TM3S 0, TM3C IHRC, PB5, PWM; goto .
        var image = Words((0, 0x2F3C), (1, 0x0183), (2, 0x2FFF), (3, 0x0195), (4, 0x2F80), (5, 0x01B5), (6, 0x2F00),
            (7, 0x01B4), (8, 0x2F26), (9, 0x01B2), (10, 0x300A));

        var small = Run(Small, image);
        var pfs154 = Run(Pdk14Models.Pfs154, image);

        Assert.False(small.Failed, small.StopReason);
        Assert.Equal(0, small.Port('B')!.PeripheralDriven & 0x20);
        Assert.Equal(0x26, ((IPdk14Io)small).Read(0x32));
        Assert.Equal(0x20, pfs154.Port('B')!.PeripheralDriven & 0x20); // TM3's PWM on PB5
    }

    [Fact]
    public void ROP_runs_at_0_and_a_write_of_anything_else_stops_the_run()
    {
        // ROP (0x3a here) 0, then 0x20 (TM2 and TM3 on 32 MHz); stopsys
        var image = Words((0, 0x2F00), (1, 0x01BA), (2, 0x2F20), (3, 0x01BA), (4, 0x0076));

        var small = Run(Small, image);
        var pfs154 = Run(Pdk14Models.Pfs154, image);

        Assert.True(small.Failed, small.StopReason);
        Assert.StartsWith("the program wrote 0x20 to ROP (I/O 0x3a), the SMALL's code options: the simulator has them at 0 " +
            "only", small.StopReason, StringComparison.Ordinal);
        Assert.False(pfs154.Failed, pfs154.StopReason); // no ROP on the PFS154: a byte kept
    }

    /// <summary>A chip of <paramref name="model"/> with <paramref name="image"/>, run for 2 ms of simulated time.</summary>
    private static Pdk14Chip Run(Pdk14ChipModel model, IntelHexImage image)
    {
        var chip = new Pdk14Chip(model, image);
        chip.Run(SimulatedChip.TicksPerSecond / 500);
        return chip;
    }

    /// <summary>An image of 2K words, these words loaded (word address, word).</summary>
    private static IntelHexImage Words(params (int Address, ushort Word)[] words)
    {
        var bytes = new byte[4096];
        Array.Fill(bytes, (byte)0xFF);
        var loaded = new bool[4096];
        foreach (var (address, word) in words)
        {
            bytes[2 * address] = (byte)word;
            bytes[2 * address + 1] = (byte)(word >> 8);
            loaded[2 * address] = loaded[2 * address + 1] = true;
        }

        return IntelHexImage.FromBytes(0, bytes, loaded, 2 * words.Length);
    }
}
