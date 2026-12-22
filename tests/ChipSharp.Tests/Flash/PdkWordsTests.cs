using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.EasyPdkProg;
using ChipSharp.Image.Hex;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Padauk;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// easypdkprog's flasher on the three Padauk cores: the words of each core it reads and writes (<see cref="PdkWords"/>:
/// a blank word, the calibration marker's <c>and a, #k</c>, the trim's <c>mov a, #k</c> and <c>mov io, a</c>), the
/// target's core from its arch's "pdk.core", the IHRC calibration's marker in each core's code, and the one-time
/// programmable check (<see cref="OtpProgram"/>) on 13-bit and 15-bit words, on test boards of the PDK13 and PDK15 (the
/// PMS150C's and PFS173's, until their boards ship, as <see cref="PadaukScratchChips"/> has them).
/// </summary>
public sealed class PdkWordsTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Theory]
    [InlineData(13, 0x1FFF, 0x1F00, 0x1400, 0x1700, 0x0080, 0x1F)]
    [InlineData(14, 0x3FFF, 0x3F00, 0x2C00, 0x2F00, 0x0180, 0x3F)]
    [InlineData(15, 0x7FFF, 0x7F00, 0x5400, 0x5700, 0x0100, 0x7F)]
    public void Each_core_has_its_own_codes_of_the_words_easypdkprog_reads_and_writes(int core, int blank, int opcodeMask, int andA,
        int movA, int movIo, int ioMask)
    {
        var words = PdkWords.For(core);

        Assert.Equal(new PdkWords(core, (ushort)blank, (ushort)opcodeMask, (ushort)andA, (ushort)movA, (ushort)movIo, (ushort)ioMask), words);
        Assert.Same(core switch { 13 => PdkWords.Pdk13, 14 => PdkWords.Pdk14, _ => PdkWords.Pdk15 }, words);
    }

    [Theory]
    [InlineData(12)]
    [InlineData(16)]
    public void There_is_no_other_core(int core)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PdkWords.For(core));
    }

    [Fact]
    public void A_targets_words_are_its_archs_cores_and_the_PDK14s_when_it_names_none()
    {
        var targets = Targets(("pdk-none", """{ "name": "pdk-none", "inherits": "stm8s103-board" }"""),
            ("pdk-16", """{ "name": "pdk-16", "inherits": "pfs154-bare", "pdk": { "core": 16 } }"""));

        Assert.Same(PdkWords.Pdk14, PdkWords.Of(PadaukScratchChips.Targets.Load("pfs154-bare")));
        Assert.Same(PdkWords.Pdk13, PdkWords.Of(PadaukScratchChips.Targets.Load("pms150c-bare")));
        Assert.Same(PdkWords.Pdk15, PdkWords.Of(PadaukScratchChips.Targets.Load("pfs173-bare")));
        Assert.Same(PdkWords.Pdk14, PdkWords.Of(targets.Load("pdk-none")));
        Assert.Equal("Target 'pdk-16': its \"pdk.core\" is \"16\"; easypdkprog's Padauk chips have the core 13, 14 or 15 " +
            "(targets/arch/pdk13.json, pdk14.json, pdk15.json).",
            Assert.Throws<ChipSharpException>(() => PdkWords.Of(targets.Load("pdk-16"))).Message);
    }

    [Fact]
    public void The_IHRC_calibrations_marker_is_the_same_ten_values_in_each_cores_and_a_k()
    {
        // 'R', 'C', 1 (the IHRC), 2000000 (0x001e8480, low byte first), 5000 mV (0x1388), IHRCR's 0x0b
        ushort[] pdk13 = [0x1452, 0x1443, 0x1401, 0x1480, 0x1484, 0x141E, 0x1400, 0x1488, 0x1413, 0x140B];

        Assert.Equal(pdk13, EasyPdkProgFlasher.IhrcCalibrationMarker(2_000_000, 5000, PdkWords.Pdk13));
        Assert.Equal(pdk13.Select(word => (ushort)(word - 0x1400 + 0x5400)), EasyPdkProgFlasher.IhrcCalibrationMarker(2_000_000, 5000, PdkWords.Pdk15));
        Assert.Equal(pdk13.Select(word => (ushort)(word - 0x1400 + 0x2C00)), EasyPdkProgFlasher.IhrcCalibrationMarker(2_000_000, 5000));
        Assert.Equal(EasyPdkProgFlasher.IhrcCalibrationMarker(8_000_000, 5000),
            EasyPdkProgFlasher.IhrcCalibrationMarker(8_000_000, 5000, PdkWords.Pdk14));
    }

    /// <summary>A PDK13 OTP chip (the PMS150C's 13-bit words): blank, written and calibrated, uncalibrated, another program.</summary>
    [Fact]
    public void A_PDK13_OTP_chip_is_compared_in_13_bit_words()
    {
        var target = Targets(("otp13", """
            { "name": "otp13", "inherits": "pdk13", "memory": { "program": { "origin": "0x0", "size": "2016", "wordSize": 2, "otp": true } } }
            """)).Load("otp13");
        ushort[] marker = [.. EasyPdkProgFlasher.IhrcCalibrationMarker(2_000_000, 5000, PdkWords.Pdk13)];
        // nop; the marker; wdreset (PDK13 0x0030); goto 11 (0x1800 | 11)
        ushort[] runs = [0x0000, .. marker, 0x0030, 0x180B];
        // easypdkprog's trim in the PDK13's codes: mov a, #0x84 (0x1784); mov io 0x0b, a (0x008b)
        ushort[] calibrated = [0x0000, 0x0000, 0x1784, 0x0000, 0x0000, 0x008B, 0x0000, 0x0000, 0x0000, 0x0000];

        var program = OtpProgram.Read(Program("Blink13.hex", runs), target);

        Assert.Equal((13, (ushort)0x1FFF, 1, 1008), (program.Core, program.Blank, program.Start, program.End));
        Assert.Equal([1], program.Calibrations);
        Assert.Equal(OtpChipState.Blank, program.Compare(Chip(1024, 0x1FFF)).State);
        Assert.Equal(new OtpComparison(OtpChipState.ThisProgram, "its clock calibrated: IHRCR 0x84"),
            program.Compare(Holding(Chip(1024, 0x1FFF), runs, calibrated)));
        Assert.Equal(new OtpComparison(OtpChipState.ThisProgramUncalibrated,
            "the IHRC calibration's words, 0x001-0x00a, do not hold a trim as easypdkprog writes it after a calibration"),
            program.Compare(Holding(Chip(1024, 0x1FFF), runs, null)));
        // only the core's 13 bits are compared: a read with bits above them is the same word
        var high = Holding(Chip(1024, 0x1FFF), runs, calibrated);
        high[12] |= 0xE000;
        Assert.Equal(OtpChipState.ThisProgram, program.Compare(high).State);
        var other = Holding(Chip(1024, 0x1FFF), runs, calibrated);
        other[12] = 0xF80C;
        Assert.Equal(new OtpComparison(OtpChipState.AnotherProgram, "word 0x00c holds 0x180c where this program has 0x180b"),
            program.Compare(other));
        // the PDK14's trim words are not the PDK13's: a chip holding them is not calibrated as easypdkprog writes it
        Assert.Equal(OtpChipState.ThisProgramUncalibrated, program.Compare(Holding(Chip(1024, 0x1FFF), runs,
            [0x0000, 0x0000, 0x2F84, 0x0000, 0x0000, 0x018B, 0x0000, 0x0000, 0x0000, 0x0000])).State);
    }

    /// <summary>A PDK15 OTP chip's 15-bit words (a test board: the PFS173 is a flash chip; the words are what matter).</summary>
    [Fact]
    public void A_PDK15_OTP_chip_is_compared_in_15_bit_words()
    {
        var target = Targets(("otp15", """
            { "name": "otp15", "inherits": "pdk15", "memory": { "program": { "origin": "0x0", "size": "6016", "wordSize": 2, "otp": true } } }
            """)).Load("otp15");
        ushort[] marker = [.. EasyPdkProgFlasher.IhrcCalibrationMarker(2_000_000, 5000, PdkWords.Pdk15)];
        ushort[] runs = [0x0000, .. marker, 0x0070, 0x600B]; // wdreset; goto 11
        ushort[] calibrated = [0x0000, 0x0000, 0x5784, 0x0000, 0x0000, 0x010B, 0x0000, 0x0000, 0x0000, 0x0000];

        var program = OtpProgram.Read(Program("Blink15.hex", runs), target);

        Assert.Equal((15, (ushort)0x7FFF, 1, 3008), (program.Core, program.Blank, program.Start, program.End));
        Assert.Equal(OtpChipState.Blank, program.Compare(Chip(3072, 0x7FFF)).State);
        Assert.Equal(new OtpComparison(OtpChipState.ThisProgram, "its clock calibrated: IHRCR 0x84"),
            program.Compare(Holding(Chip(3072, 0x7FFF), runs, calibrated)));
        var other = Holding(Chip(3072, 0x7FFF), runs, calibrated);
        other[0x100] = 0x0000;
        Assert.Equal(new OtpComparison(OtpChipState.AnotherProgram, "word 0x100 holds 0x0000 where this program has 0x7fff"),
            program.Compare(other));
    }

    /// <summary>The shipped targets, the scratch chips, and <paramref name="targets"/> (in targets/test), in the scratch folder.</summary>
    private TargetLoader Targets(params (string Name, string Json)[] targets)
    {
        var folder = TargetFiles.WithShipped(Path.Combine(_scratch, "targets"), targets);
        PadaukScratchChips.WriteUnshipped(folder);
        return new TargetLoader(folder);
    }

    /// <summary>A chip's words as easypdkprog reads a new one: blank but word 0 (the system's, not compared).</summary>
    private static ushort[] Chip(int words, ushort blank)
    {
        var chip = new ushort[words];
        Array.Fill(chip, blank);
        chip[0] = 0x0F0F;
        return chip;
    }

    /// <summary><paramref name="chip"/> after easypdkprog wrote <paramref name="program"/> and calibrated it so (null: --nocalibrate).</summary>
    private static ushort[] Holding(ushort[] chip, ushort[] program, ushort[]? calibrated)
    {
        program.AsSpan(1).CopyTo(chip.AsSpan(1));
        calibrated?.CopyTo(chip.AsSpan(1));
        return chip;
    }

    /// <summary>A program's .hex: <paramref name="words"/> from word 0, two bytes a word, low byte first.</summary>
    private string Program(string name, ushort[] words)
    {
        using var stream = new MemoryStream();
        IntelHexImageFormat.Write([(0u, words.SelectMany(word => new[] { (byte)word, (byte)(word >> 8) }).ToArray())], 0, stream);
        Directory.CreateDirectory(_scratch);
        var path = Path.Combine(_scratch, name);
        File.WriteAllText(path, Encoding.ASCII.GetString(stream.ToArray()));
        return path;
    }
}
