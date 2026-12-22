using ChipSharp.Simulators;
using ChipSharp.Simulators.Pdk14;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// chipsim's Padauk chips of the PDK13 and PDK15 cores, on programs of a few words encoded here for their core: the
/// PMS150C (chipsim's "pms150c": 1K words, 64 bytes, port A only, TM2's outputs on PA3 and PA4) and the PFS173
/// ("pfs173": 3K words of a 4K core, 256 bytes, its factory trims at 0xBED and 0xBEE, xor io, a refused); every chip's
/// model within its core; and the errors of a model that does not fit its core, word for word.
/// </summary>
public sealed class PdkChipModelTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>Every chip chipsim has of the Padauk family: its model fits its core, as the chip's constructor checks.</summary>
    [Fact]
    public void Every_Padauk_chips_model_fits_its_core()
    {
        var path = Image("stop.ihx", PdkCore.Pdk14, (0, PdkOp.Stopsys, 0));
        var padauk = Simulation.Chips.Keys.Where(name => name.StartsWith("pfs", StringComparison.Ordinal)
            || name.StartsWith("pms", StringComparison.Ordinal)).ToList();

        Assert.Contains("pms150c", padauk);
        Assert.Contains("pfs173", padauk);
        foreach (var name in padauk)
        {
            var model = Assert.IsType<Pdk14Chip>(Simulation.Chips[name](path)).Model;
            Assert.Equal(name, model.Name.ToLowerInvariant());
            Assert.InRange(model.RomWords, 1, model.Core.ProgramWords);
            Assert.InRange(model.RamBytes, 1, model.Core.RamBytes);
            Assert.All(model.IoRegisters, register => Assert.InRange(register.Value, 0, model.Core.IoSpace - 1));
            Assert.Equal(model.HasPortB, model.IoRegisters.ContainsKey("pb"));
        }

        Assert.Same(PdkCore.Pdk13, Pdk14Models.Pms150c.Core);
        Assert.Same(PdkCore.Pdk15, Pdk14Models.Pfs173.Core);
        Assert.Same(PdkCore.Pdk14, Pdk14Models.Pfs154.Core);
    }

    [Fact]
    public void Chipsims_pms150c_has_1K_words_of_13_bits_blank_past_the_image_and_port_A_only()
    {
        var chip = Assert.IsType<Pdk14Chip>(Simulation.Chips["pms150c"](Image("stop.ihx", PdkCore.Pdk13, (0, PdkOp.Stopsys, 0))));

        Assert.Same(Pdk14Models.Pms150c, chip.Model);
        Assert.Equal(("PMS150C", 1024, 64), (chip.Name, chip.Cpu.Rom.Length, chip.Ram.Length));
        Assert.Equal(0x0036, chip.Cpu.Rom[0]); // stopsys, PDK13's
        Assert.All(chip.Cpu.Rom.Skip(1), word => Assert.Equal(0x1FFF, word));
        Assert.Equal(["A"], chip.Ports.Select(port => port.Letter.ToString()));
        Assert.Null(chip.Port('B'));
        Assert.Equal(0xF9, chip.Ports[0].Pins);
        Assert.Null(chip.Model.IhrcTrimWord);
    }

    [Fact]
    public void Chipsim_refuses_a_pin_the_PMS150C_does_not_have_and_names_those_it_has()
    {
        using var printed = new StringWriter();
        using var errors = new StringWriter();

        var exitCode = Simulation.Command(["pms150c", Image("stop.ihx", PdkCore.Pdk13, (0, PdkOp.Stopsys, 0)), "--input", "PB0=high"],
            printed, errors);

        Assert.Equal(2, exitCode);
        Assert.Contains("chipsim: the PMS150C has no pin PB0; it has PA0, PA3, PA4, PA5, PA6, PA7.", printed + errors.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>The PMS150C's TM2 output codes (TM2C bits 3-2): 10 PA3, 11 PA4, 01 reserved (no pin), 00 none.</summary>
    [Theory]
    [InlineData(0, 0x00)]
    [InlineData(1, 0x00)]
    [InlineData(2, 0x08)]
    [InlineData(3, 0x10)]
    public void The_PMS150Cs_TM2_drives_PA3_or_PA4_by_its_output_code(int code, int pins)
    {
        // CLKMD IHRC / 8; PAC all outputs; TM2B 0x80, TM2S 0, TM2C the IHRC, the code, PWM; goto .
        var core = PdkCore.Pdk13;
        var chip = new Pdk14Chip(Pdk14Models.Pms150c, Words(core,
            (PdkOp.MovAK, 0x3C), (PdkOp.MovIoA, 0x03), (PdkOp.MovAK, 0xFF), (PdkOp.MovIoA, 0x11), (PdkOp.MovAK, 0x80),
            (PdkOp.MovIoA, 0x09), (PdkOp.MovAK, 0x00), (PdkOp.MovIoA, 0x17), (PdkOp.MovAK, 0x22 | (code << 2)), (PdkOp.MovIoA, 0x1C),
            (PdkOp.Goto, 10)));

        chip.Run(SimulatedChip.TicksPerSecond / 500);

        Assert.False(chip.Failed, chip.StopReason);
        Assert.Equal(pins, chip.Port('A')!.PeripheralDriven & 0x18);
    }

    [Fact]
    public void Chipsims_pfs173_has_its_factory_trims_at_0xbed_and_0xbee_in_15_bit_words_blank_past_3K()
    {
        var chip = Assert.IsType<Pdk14Chip>(Simulation.Chips["pfs173"](Image("stop.ihx", PdkCore.Pdk15, (0, PdkOp.Stopsys, 0))));

        Assert.Same(Pdk14Models.Pfs173, chip.Model);
        Assert.Equal(("PFS173", 4096, 256), (chip.Name, chip.Cpu.Rom.Length, chip.Ram.Length));
        Assert.Equal((0x0280, 0x0280), (chip.Cpu.Rom[0xBED], chip.Cpu.Rom[0xBEE])); // ret #0x80
        Assert.Equal(0x7FFF, chip.Cpu.Rom[0xBEC]);
        Assert.All(chip.Cpu.Rom.Skip(3072), word => Assert.Equal(0x7FFF, word));
        Assert.Equal(["A", "B"], chip.Ports.Select(port => port.Letter.ToString()));
    }

    [Fact]
    public void The_PFS173_runs_its_factory_trims_ret_k_and_stops_at_xor_io_a_saying_why()
    {
        // call 0xbed; mov.io ihrcr, a; xor.io pa, a
        var core = PdkCore.Pdk15;
        var chip = new Pdk14Chip(Pdk14Models.Pfs173, Words(core, (PdkOp.Call, 0xBED), (PdkOp.MovIoA, 0x0B), (PdkOp.XorIoA, 0x10)));

        chip.Run(SimulatedChip.TicksPerSecond / 100);

        Assert.True(chip.Failed);
        Assert.Equal(0x80, chip.Cpu.A);
        Assert.Equal("the program ran xor io, a (0x0090) at pc 0x002: the PFS173 may not have xor io, a: free-pdk's PDK15 table " +
            "marks it not supported there, though its datasheet (7.4) lists it; until a real chip answers, ChipSharp toggles a " +
            "pin without it on PDK15", chip.StopReason);
    }

    [Fact]
    public void An_image_past_the_PMS150Cs_1K_words_is_refused()
    {
        var path = Path.Combine(_scratch, "past.ihx");
        Directory.CreateDirectory(_scratch);
        File.WriteAllText(path, ":020800003600C0\n:00000001FF\n"); // stopsys at word 0x400

        var error = Assert.Throws<ImageException>(() => Pdk14Chip.Load(Pdk14Models.Pms150c, path));

        Assert.Contains("outside the PMS150C's 1024 words of program memory (byte addresses) (0x0000-0x07ff)", error.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_model_that_does_not_fit_its_core_is_an_error_that_says_which_part()
    {
        var image = Words(PdkCore.Pdk13, (PdkOp.Stopsys, 0));
        string Error(Pdk14ChipModel model) => Assert.ThrowsAny<ArgumentException>(() => new Pdk14Chip(model, image)).Message;

        var registers = Pdk14Models.Pms150c.IoRegisters.ToDictionary();
        registers["misc"] = 0x26;
        Assert.StartsWith("The PMS150C's model puts I/O register 'misc' at 0x26, outside the PDK13 core's I/O space (0x00-0x1f).",
            Error(Pdk14Models.Pms150c with { IoRegisters = registers }), StringComparison.Ordinal);
        Assert.StartsWith("A PDK13 chip has at most 1024 words of program memory.",
            Error(Pdk14Models.Pms150c with { RomWords = 2048 }), StringComparison.Ordinal);
        Assert.StartsWith("A PDK13 chip has at most 64 bytes of RAM.",
            Error(Pdk14Models.Pms150c with { RamBytes = 128 }), StringComparison.Ordinal);
        Assert.Equal("The PMS150C's model gives 3 pins for TM2's output codes, not 4 (codes 0-3).",
            Error(Pdk14Models.Pms150c with { Tm2Outputs = [null, "PA3", "PA4"] }));
        Assert.Equal("The PMS150C's model has TM2 drive PB2, a pin it does not have.",
            Error(Pdk14Models.Pms150c with { Tm2Outputs = [null, "PB2", "PA3", "PA4"] }));
    }

    /// <summary>An image of <paramref name="core"/>'s words from word 0 (each low byte first, as SDCC's .ihx has them).</summary>
    private static IntelHexImage Words(PdkCore core, params (PdkOp Op, int Operand)[] program)
    {
        var bytes = new byte[2 * core.ProgramWords];
        Array.Fill(bytes, (byte)0xFF);
        var loaded = new bool[bytes.Length];
        for (var i = 0; i < program.Length; i++)
        {
            var word = core.Encode(program[i].Op, program[i].Operand);
            bytes[2 * i] = (byte)word;
            bytes[2 * i + 1] = (byte)(word >> 8);
            loaded[2 * i] = loaded[2 * i + 1] = true;
        }

        return IntelHexImage.FromBytes(0, bytes, loaded, 2 * program.Length);
    }

    /// <summary>An Intel HEX file of <paramref name="core"/>'s words at their word addresses, in the scratch folder.</summary>
    private string Image(string name, PdkCore core, params (int Address, PdkOp Op, int Operand)[] words)
    {
        Directory.CreateDirectory(_scratch);
        var path = Path.Combine(_scratch, name);
        var lines = words.Select(word =>
        {
            var value = core.Encode(word.Op, word.Operand);
            byte[] record = [2, (byte)(2 * word.Address >> 8), (byte)(2 * word.Address), 0, (byte)value, (byte)(value >> 8)];
            return ":" + Convert.ToHexString([.. record, (byte)-record.Sum(b => b)]);
        });
        File.WriteAllText(path, string.Join('\n', lines) + "\n:00000001FF\n");
        return path;
    }
}
