using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Simulators.Pdk14;
using ChipSharp.Toolchain.Sdcc;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// chipsim's Padauk cores (<see cref="PdkCore"/>: PDK13, PDK14, PDK15), as data: their widths; every form of every
/// instruction, assembled by SDCC 4.6.0's sdaspdk13, sdaspdk14 and sdaspdk15 at its smallest and largest operands,
/// decoded back to the source's operation, operand and bit, and the forms each assembler refuses being the ones its core
/// lacks; the codes no core has; and Encode, the way back, for every word each core decodes. A new core is a row of
/// these theories.
/// </summary>
public sealed partial class PdkCoreTests
{
    public static TheoryData<int> Cores => new() { 13, 14, 15 };

    private static PdkCore Core(int number) => PdkCore.All.Single(core => core.Number == number);

    [Theory]
    [InlineData(13, 0x1FFF, 1024, 32, 64, 16, 32)]
    [InlineData(14, 0x3FFF, 2048, 64, 128, 64, 128)]
    [InlineData(15, 0x7FFF, 4096, 128, 256, 128, 256)]
    public void Each_core_has_its_instruction_sets_widths(int number, int wordMask, int programWords, int ioSpace, int ramBytes,
        int bitMemorySpace, int wordMemorySpace)
    {
        var core = Core(number);

        Assert.Equal((wordMask, programWords, ioSpace, ramBytes, bitMemorySpace, wordMemorySpace),
            (core.WordMask, core.ProgramWords, core.IoSpace, core.RamBytes, core.BitMemorySpace, core.WordMemorySpace));
        Assert.Equal((ushort)wordMask, core.BlankWord);
        Assert.Equal($"PDK{number}", core.Name);
        Assert.Equal(core.Name, core.ToString());
    }

    [Fact]
    public void The_cores_are_PDK13_PDK14_and_PDK15_in_that_order()
    {
        Assert.Equal([13, 14, 15], PdkCore.All.Select(core => core.Number));
        Assert.Same(PdkCore.Pdk13, PdkCore.All[0]);
        Assert.Same(PdkCore.Pdk14, PdkCore.All[1]);
        Assert.Same(PdkCore.Pdk15, PdkCore.All[2]);
    }

    /// <summary>What each core lacks of what the three share (free-pdk's tables; mul in none, as no chip here has it).</summary>
    [Fact]
    public void Each_core_has_its_tables_instructions_and_lacks_the_rest()
    {
        static IEnumerable<PdkOp> Lacking(PdkCore core) =>
            Enum.GetValues<PdkOp>().Where(op => op != PdkOp.Unknown && !core.Has(op));

        Assert.Equal(
            [
                PdkOp.Ldtabl, PdkOp.Ldtabh, PdkOp.SwapcIo, PdkOp.CompAM, PdkOp.CompMA, PdkOp.NaddAM, PdkOp.NaddMA, PdkOp.NmovAM,
                PdkOp.NmovMA, PdkOp.SwapM, PdkOp.CneqsnAM, PdkOp.CneqsnAK,
            ],
            Lacking(PdkCore.Pdk13));
        Assert.Equal([PdkOp.Ldtabl, PdkOp.Ldtabh, PdkOp.NmovAM, PdkOp.NmovMA, PdkOp.SwapM], Lacking(PdkCore.Pdk14));
        Assert.Empty(Lacking(PdkCore.Pdk15));
        Assert.All(PdkCore.All, core => Assert.False(core.Has(PdkOp.Unknown)));
    }

    [Fact]
    public void A_code_a_core_does_not_have_decodes_as_unknown()
    {
        // mul: every assembler has it, no core here
        Assert.Equal(default, PdkCore.Pdk13.Decode(0x003C));
        Assert.Equal(default, PdkCore.Pdk14.Decode(0x007C));
        Assert.Equal(default, PdkCore.Pdk15.Decode(0x007C));
        int[] pdk13 =
        [
            0x0001, 0x0014, 0x0015, 0x0016, 0x001F, 0x0031, 0x0034, .. Enumerable.Range(0x0BC0, 0x40), .. Enumerable.Range(0x1300, 0x100),
        ];
        int[] pdk15 = [.. Enumerable.Range(0x0300, 0x200), .. Enumerable.Range(0x0B00, 0x100), .. Enumerable.Range(0x5800, 0x400)];
        Assert.All(pdk13, word => Assert.True(PdkCore.Pdk13.Decode(word) == default, $"0x{word:x4} on the PDK13"));
        Assert.All(pdk15, word => Assert.True(PdkCore.Pdk15.Decode(word) == default, $"0x{word:x4} on the PDK15"));
    }

    [Theory]
    [InlineData(13, 0x2000)]
    [InlineData(14, 0x4000)]
    [InlineData(15, 0x8000)]
    public void A_word_with_bits_above_the_cores_width_decodes_as_unknown(int number, int bit)
    {
        var core = Core(number);

        Assert.Equal(default, core.Decode(bit));
        Assert.Equal(default, core.Decode(bit | 0x0000)); // nop's code, with the bit above
        Assert.Equal(default, core.Decode(0xFFFF));
        Assert.Equal(default, core.Decode(-1));
    }

    [Fact]
    public void The_PDK15_has_nmov_and_swap_m_from_free_pdks_table_which_its_assembler_does_not_take()
    {
        Assert.Equal(new PdkInstruction(PdkOp.NmovAM, 0x00, 0), PdkCore.Pdk15.Decode(0x0800));
        Assert.Equal(new PdkInstruction(PdkOp.NmovAM, 0x12, 0), PdkCore.Pdk15.Decode(0x0812));
        Assert.Equal(new PdkInstruction(PdkOp.NmovMA, 0xFF, 0), PdkCore.Pdk15.Decode(0x09FF));
        Assert.Equal(new PdkInstruction(PdkOp.SwapM, 0x34, 0), PdkCore.Pdk15.Decode(0x0A34));
    }

    [Fact]
    public void A_PDK13_bit_instruction_on_RAM_has_its_bit_in_bits_5_to_7_and_its_address_in_0_to_3()
    {
        Assert.Equal(new PdkInstruction(PdkOp.T1snM, 0x01, 7), PdkCore.Pdk13.Decode(0x02F1));
        Assert.Equal(new PdkInstruction(PdkOp.Set1M, 0x0F, 0), PdkCore.Pdk13.Decode(0x031F));
        Assert.Equal(new PdkInstruction(PdkOp.T0snIo, 0x1F, 7), PdkCore.Pdk13.Decode(0x0CFF));
    }

    /// <summary>Every word a core decodes encodes back to itself: the tables and Encode agree, form by form.</summary>
    [Theory]
    [MemberData(nameof(Cores))]
    public void Every_word_a_core_decodes_encodes_back_to_itself(int number)
    {
        var core = Core(number);
        var decoded = 0;

        for (var word = 0; word <= core.WordMask; word++)
        {
            var instruction = core.Decode(word);
            if (instruction.Op == PdkOp.Unknown)
            {
                continue;
            }

            decoded++;
            Assert.True(core.Encode(instruction.Op, instruction.Operand, instruction.Bit) == word,
                $"0x{word:x4}: {PdkCore.Mnemonic(instruction.Op)} 0x{instruction.Operand:x} bit {instruction.Bit}");
        }

        Assert.True(decoded > core.WordMask / 2, $"{decoded} words decode on the {core}");
        Assert.All(core.Operations.Distinct(), op => Assert.True(core.Has(op)));
    }

    [Fact]
    public void Encode_refuses_an_operand_its_field_cannot_hold_and_an_operation_the_core_lacks()
    {
        // no silent truncation, as the assemblers do: mov io, a reaches 0x1f on the PDK13
        Assert.Equal(0x009F, PdkCore.Pdk13.Encode(PdkOp.MovIoA, 0x1F));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdkCore.Pdk13.Encode(PdkOp.MovIoA, 0x20));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdkCore.Pdk14.Encode(PdkOp.T0snIo, 0x05, 8));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdkCore.Pdk14.Encode(PdkOp.MovIoA, 0x05, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdkCore.Pdk14.Encode(PdkOp.Ldt16, 0x11)); // an odd word address
        Assert.Throws<ArgumentOutOfRangeException>(() => PdkCore.Pdk13.Encode(PdkOp.T1snM, 0x10, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdkCore.Pdk13.Encode(PdkOp.Goto, 0x400));
        var swapc = Assert.Throws<ArgumentException>(() => PdkCore.Pdk13.Encode(PdkOp.SwapcIo, 0x05, 3));
        Assert.StartsWith("The PDK13 core has no swapc io.n.", swapc.Message, StringComparison.Ordinal);
        Assert.StartsWith("The PDK14 core has no nmov a, m.",
            Assert.Throws<ArgumentException>(() => PdkCore.Pdk14.Encode(PdkOp.NmovAM, 0x10)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_factory_trims_ret_k_is_each_cores_own_code()
    {
        Assert.Equal(0x0180, PdkCore.Pdk13.Encode(PdkOp.RetK, 0x80));
        Assert.Equal(0x0280, PdkCore.Pdk14.Encode(PdkOp.RetK, 0x80));
        Assert.Equal(0x0280, PdkCore.Pdk15.Encode(PdkOp.RetK, 0x80));
    }

    [Theory]
    [InlineData(PdkOp.XorIoA, "xor io, a")]
    [InlineData(PdkOp.T1snM, "t1sn m.n")]
    [InlineData(PdkOp.RetK, "ret k")]
    [InlineData(PdkOp.AddMA, "add m, a")]
    [InlineData(PdkOp.MovAM, "mov a, m")]
    [InlineData(PdkOp.SlcM, "slc m")]
    [InlineData(PdkOp.CneqsnAM, "cneqsn a, m")]
    [InlineData(PdkOp.CneqsnAK, "cneqsn a, k")]
    [InlineData(PdkOp.NmovMA, "nmov m, a")]
    [InlineData(PdkOp.Unknown, "an unknown code")]
    public void Each_operation_has_free_pdks_mnemonic(PdkOp op, string mnemonic)
    {
        Assert.Equal(mnemonic, PdkCore.Mnemonic(op));
    }

    /// <summary>
    /// Every form of every instruction (<see cref="Forms"/>), at the smallest and largest operands of its field, assembled
    /// by the core's own assembler: each form it assembles decodes to the source's operation, operand and bit (goto and
    /// call: the operation, as the listing gives a byte address); each it refuses is one the core lacks (nmov aside, which
    /// sdaspdk15 refuses and the PFS173 has, by free-pdk's table: the test above); every operation of the core is among
    /// those assembled; mul, which every assembler takes, decodes as unknown.
    /// </summary>
    [SdccTheory]
    [MemberData(nameof(Cores))]
    public void Every_form_the_cores_assembler_takes_decodes_as_its_source_and_every_form_it_refuses_the_core_lacks(int number)
    {
        var core = Core(number);
        var forms = Forms(core).ToList();
        var folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", $"pdk{number}-forms-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var listed = Assemble($"sdaspdk{number}", forms.Select(form => form.Text), folder);
            var assembled = new HashSet<PdkOp>();
            var matched = 0;
            for (var i = 0; i < forms.Count; i++)
            {
                var (text, op, operand, bit) = forms[i];
                var word = listed[i];
                if (word is null)
                {
                    Assert.True(!core.Has(op) || (op is PdkOp.NmovAM or PdkOp.NmovMA && number == 15),
                        $"{core}: its assembler refuses '{text}', which the core has");
                    continue;
                }

                var decoded = core.Decode(word.Value);
                if (op == PdkOp.Unknown)
                {
                    Assert.True(decoded.Op == PdkOp.Unknown, $"{core}: '{text}' (0x{word:x4}) decodes as {PdkCore.Mnemonic(decoded.Op)}");
                    continue;
                }

                Assert.True(core.Has(op), $"{core}: its assembler takes '{text}' (0x{word:x4}), which the core lacks");
                var expected = op is PdkOp.Goto or PdkOp.Call
                    ? new PdkInstruction(op, decoded.Operand, 0)
                    : new PdkInstruction(op, (ushort)(operand ?? 0), (byte)(bit ?? 0));
                Assert.True(expected == decoded, $"{core}: '{text}' is 0x{word:x4}, decoded {PdkCore.Mnemonic(decoded.Op)} " +
                    $"0x{decoded.Operand:x} bit {decoded.Bit}");
                assembled.Add(op);
                matched++;
            }

            Assert.Equal(core.Operations.Where(op => op is not (PdkOp.NmovAM or PdkOp.NmovMA)).Distinct().Order(), assembled.Order());
            Assert.True(matched > 200, $"{matched} forms matched on the {core}");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// The forms in sdaspdk's syntax, each with what it is: no operand; I/O 0, 1 and the last of the I/O space (with bit 0
    /// and 7 for a bit instruction); RAM 0, 1 and the last a byte instruction reaches; a bit instruction's 0, 1 and last
    /// (bits 0, 7); a 16-bit instruction's 0, 2 and last even address; k 0x00, 0x5A, 0xFF; goto and call.
    /// </summary>
    private static IEnumerable<(string Text, PdkOp Op, int? Operand, int? Bit)> Forms(PdkCore core)
    {
        static string H(int value) => string.Create(CultureInfo.InvariantCulture, $"0x{value:x2}");
        (string, PdkOp)[] none =
        [
            ("nop", PdkOp.Nop), ("ldsptl", PdkOp.Ldsptl), ("ldspth", PdkOp.Ldspth), ("addc a", PdkOp.AddcA), ("subc a", PdkOp.SubcA),
            ("izsn a", PdkOp.IzsnA), ("dzsn a", PdkOp.DzsnA), ("pcadd a", PdkOp.PcaddA), ("not a", PdkOp.NotA), ("neg a", PdkOp.NegA),
            ("sr a", PdkOp.SrA), ("sl a", PdkOp.SlA), ("src a", PdkOp.SrcA), ("slc a", PdkOp.SlcA), ("swap a", PdkOp.SwapA),
            ("wdreset", PdkOp.Wdreset), ("pushaf", PdkOp.Pushaf), ("popaf", PdkOp.Popaf), ("reset", PdkOp.Reset),
            ("stopsys", PdkOp.Stopsys), ("stopexe", PdkOp.Stopexe), ("engint", PdkOp.Engint), ("disgint", PdkOp.Disgint),
            ("ret", PdkOp.Ret), ("reti", PdkOp.Reti), ("mul", PdkOp.Unknown),
        ];
        foreach (var (text, op) in none)
        {
            yield return (text, op, null, null);
        }

        string[] bitNames = ["t0sn", "t1sn", "set0", "set1"];
        foreach (var io in new[] { 0, 1, core.IoSpace - 1 })
        {
            yield return ($"xor.io {H(io)}, a", PdkOp.XorIoA, io, null);
            yield return ($"mov.io {H(io)}, a", PdkOp.MovIoA, io, null);
            yield return ($"mov.io a, {H(io)}", PdkOp.MovAIo, io, null);
            foreach (var n in new[] { 0, 7 })
            {
                yield return ($"swapc.io {H(io)}, #{n}", PdkOp.SwapcIo, io, n);
                for (var b = 0; b < 4; b++)
                {
                    yield return ($"{bitNames[b]}.io {H(io)}, #{n}", (PdkOp)((int)PdkOp.T0snIo + b), io, n);
                }
            }
        }

        string[] constantNames = ["add", "sub", "ceqsn", "cneqsn", "and", "or", "xor", "mov"];
        foreach (var k in new[] { 0x00, 0x5A, 0xFF })
        {
            yield return ($"ret #{H(k)}", PdkOp.RetK, k, null);
            for (var c = 0; c < constantNames.Length; c++)
            {
                yield return ($"{constantNames[c]} a, #{H(k)}", (PdkOp)((int)PdkOp.AddAK + c), k, null);
            }
        }

        foreach (var m in new[] { 0, 2, core.WordMemorySpace - 2 })
        {
            yield return ($"stt16 {H(m)}", PdkOp.Stt16, m, null);
            yield return ($"ldt16 {H(m)}", PdkOp.Ldt16, m, null);
            yield return ($"idxm {H(m)}, a", PdkOp.IdxmMA, m, null);
            yield return ($"idxm a, {H(m)}", PdkOp.IdxmAM, m, null);
            yield return ($"ldtabl {H(m)}", PdkOp.Ldtabl, m, null);
            yield return ($"ldtabh {H(m)}", PdkOp.Ldtabh, m, null);
        }

        foreach (var m in new[] { 0, 1, core.BitMemorySpace - 1 })
        {
            foreach (var n in new[] { 0, 7 })
            {
                for (var b = 0; b < 4; b++)
                {
                    yield return ($"{bitNames[b]} {H(m)}, #{n}", (PdkOp)((int)PdkOp.T0snM + b), m, n);
                }
            }
        }

        string[] byteNames = ["add", "sub", "addc", "subc", "and", "or", "xor", "mov"];
        string[] unaryNames = ["addc", "subc", "izsn", "dzsn", "inc", "dec", "clear", "xch", "not", "neg", "sr", "sl", "src", "slc"];
        foreach (var m in new[] { 0, 1, core.RamBytes - 1 })
        {
            yield return ($"comp a, {H(m)}", PdkOp.CompAM, m, null);
            yield return ($"comp {H(m)}, a", PdkOp.CompMA, m, null);
            yield return ($"nadd a, {H(m)}", PdkOp.NaddAM, m, null);
            yield return ($"nadd {H(m)}, a", PdkOp.NaddMA, m, null);
            yield return ($"nmov a, {H(m)}", PdkOp.NmovAM, m, null);
            yield return ($"nmov {H(m)}, a", PdkOp.NmovMA, m, null);
            yield return ($"swap {H(m)}", PdkOp.SwapM, m, null);
            yield return ($"ceqsn a, {H(m)}", PdkOp.CeqsnAM, m, null);
            yield return ($"cneqsn a, {H(m)}", PdkOp.CneqsnAM, m, null);
            for (var i = 0; i < byteNames.Length; i++)
            {
                yield return ($"{byteNames[i]} {H(m)}, a", (PdkOp)((int)PdkOp.AddMA + i), m, null);
                yield return ($"{byteNames[i]} a, {H(m)}", (PdkOp)((int)PdkOp.AddAM + i), m, null);
            }

            for (var i = 0; i < unaryNames.Length; i++)
            {
                yield return ($"{unaryNames[i]} {H(m)}", (PdkOp)((int)PdkOp.AddcM + i), m, null);
            }
        }

        foreach (var (name, op) in new[] { ("goto", PdkOp.Goto), ("call", PdkOp.Call) })
        {
            yield return ($"{name} 0x000", op, null, null);
            yield return ($"{name} 0x100", op, null, null);
        }
    }

    /// <summary>
    /// Assembles <paramref name="lines"/> with <paramref name="assembler"/> (-l) and reads back each line's word, or null
    /// for a line it refused (flagged in the listing: an error, even where it lists bytes; the run's exit code is then not
    /// 0, which is expected here).
    /// </summary>
    private static List<int?> Assemble(string assembler, IEnumerable<string> lines, string folder)
    {
        var source = lines.ToList();
        var bin = Path.GetDirectoryName(new SdccToolchain().FindSdcc())!;
        File.WriteAllLines(Path.Combine(folder, "forms.asm"), ["\t.module forms", "\t.area CODE", .. source.Select(line => "\t" + line)]);
        var start = new ProcessStartInfo(Path.Combine(bin, assembler + ".exe"), "-l -o forms.rel forms.asm")
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using (var process = Process.Start(start)!)
        {
            process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit();
        }

        var words = new int?[source.Count];
        var seen = new bool[source.Count];
        foreach (var line in File.ReadAllLines(Path.Combine(folder, "forms.lst")))
        {
            var match = ListingLine().Match(line);
            if (!match.Success)
            {
                continue;
            }

            var index = int.Parse(match.Groups["line"].Value, CultureInfo.InvariantCulture) - 3;
            if (index < 0 || index >= source.Count)
            {
                continue;
            }

            seen[index] = true;
            var bytes = match.Groups["bytes"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            words[index] = match.Groups["flag"].Value.Length == 0 && bytes.Length == 2
                ? Convert.ToInt32(bytes[1] + bytes[0], 16)
                : null;
        }

        Assert.All(Enumerable.Range(0, source.Count), i => Assert.True(seen[i], $"'{source[i]}' is not in the listing"));
        return [.. words];
    }

    // "      000000 00 12                    7 	ceqsn a, #0", "o     000002                          4 	cneqsn a, #0x12"
    [GeneratedRegex(@"^(?<flag>[a-z]?)\s+[0-9A-F]{6}(?<bytes>(?: [0-9A-F]{2})*)\s+(?<line>\d+)\s")]
    private static partial Regex ListingLine();
}
