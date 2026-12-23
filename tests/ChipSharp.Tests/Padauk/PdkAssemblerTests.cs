using ChipSharp.Abstractions;
using ChipSharp.Toolchain.Padauk;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// ChipSharp's own Padauk assembler (<see cref="PdkAssembler"/>) on the language docs/contributing/padauk-backend.md
/// fixes: each instruction form's word on each core (<see cref="PdkCore.Encode"/>'s, which chipsim decodes), the labels
/// and numeric local labels, the expressions (sdaspdk14's precedence), the conditionals and includes, what a file gives
/// and takes, and the mistakes, each with its file and line. That it gives sdaspdk's words for the runtime's files is
/// <see cref="PdkAssemblerOracleTests"/>'s.
/// </summary>
public sealed class PdkAssemblerTests
{
    private static PdkCore Core(int number) => PdkCore.All.Single(core => core.Number == number);

    private static PdkObject Assemble(string text, int core = 14, Func<string, string?>? includes = null) =>
        new PdkAssembler(Core(core), includes).Assemble("t.s", text);

    /// <summary>The words of <paramref name="lines"/>, in the area CODE.</summary>
    private static IReadOnlyList<ushort> Words(int core, params string[] lines) =>
        Assemble("    .area CODE\n" + string.Join('\n', lines.Select(line => "    " + line)) + "\n", core)
            .Sections.Single(section => section.Area == "CODE").Words;

    private static string Error(string text, int core = 14, Func<string, string?>? includes = null) =>
        Assert.Throws<ChipSharpException>(() => Assemble(text, core, includes)).Message;

    public static TheoryData<int> Cores => new() { 13, 14, 15 };

    [Theory]
    [MemberData(nameof(Cores))]
    public void Each_form_assembles_to_the_cores_own_word(int number)
    {
        var core = Core(number);
        (string Text, PdkOp Op, int Operand, int Bit)[] forms =
        [
            ("nop", PdkOp.Nop, 0, 0), ("ldsptl", PdkOp.Ldsptl, 0, 0), ("ldspth", PdkOp.Ldspth, 0, 0),
            ("addc a", PdkOp.AddcA, 0, 0), ("subc a", PdkOp.SubcA, 0, 0), ("izsn a", PdkOp.IzsnA, 0, 0),
            ("dzsn a", PdkOp.DzsnA, 0, 0), ("pcadd a", PdkOp.PcaddA, 0, 0), ("not a", PdkOp.NotA, 0, 0),
            ("neg a", PdkOp.NegA, 0, 0), ("sr a", PdkOp.SrA, 0, 0), ("sl a", PdkOp.SlA, 0, 0), ("src a", PdkOp.SrcA, 0, 0),
            ("slc a", PdkOp.SlcA, 0, 0), ("swap a", PdkOp.SwapA, 0, 0), ("wdreset", PdkOp.Wdreset, 0, 0),
            ("push af", PdkOp.Pushaf, 0, 0), ("pushaf", PdkOp.Pushaf, 0, 0), ("pop af", PdkOp.Popaf, 0, 0),
            ("popaf", PdkOp.Popaf, 0, 0), ("reset", PdkOp.Reset, 0, 0), ("stopsys", PdkOp.Stopsys, 0, 0),
            ("stopexe", PdkOp.Stopexe, 0, 0), ("engint", PdkOp.Engint, 0, 0), ("disgint", PdkOp.Disgint, 0, 0),
            ("ret", PdkOp.Ret, 0, 0), ("reti", PdkOp.Reti, 0, 0),
            ("mov.io 0x10, a", PdkOp.MovIoA, 0x10, 0), ("mov.io a, 0x1f", PdkOp.MovAIo, 0x1f, 0),
            ("mov.io a, sp", PdkOp.MovAIo, 2, 0), ("mov.io f, a", PdkOp.MovIoA, 0, 0), ("ret #0xff", PdkOp.RetK, 0xff, 0),
            ("ret #-1", PdkOp.RetK, 0xff, 0), ("stt16 0x1e", PdkOp.Stt16, 0x1e, 0), ("ldt16 2", PdkOp.Ldt16, 2, 0),
            ("idxm 4, a", PdkOp.IdxmMA, 4, 0), ("idxm a, 6", PdkOp.IdxmAM, 6, 0),
            ("t0sn 0x0f, #7", PdkOp.T0snM, 0x0f, 7), ("t1sn 3.2", PdkOp.T1snM, 3, 2), ("set0 1, #0", PdkOp.Set0M, 1, 0),
            ("set1 0x0e, #4", PdkOp.Set1M, 0x0e, 4), ("t0sn.io f, #1", PdkOp.T0snIo, 0, 1),
            ("t1sn.io 0x10.6", PdkOp.T1snIo, 0x10, 6), ("set0.io 0x1d, #3", PdkOp.Set0Io, 0x1d, 3),
            ("set1.io 0x11, #5", PdkOp.Set1Io, 0x11, 5),
            ("add 0x3f, a", PdkOp.AddMA, 0x3f, 0), ("sub a, 0x20", PdkOp.SubAM, 0x20, 0), ("addc 5, a", PdkOp.AddcMA, 5, 0),
            ("subc a, 6", PdkOp.SubcAM, 6, 0), ("and 7, a", PdkOp.AndMA, 7, 0), ("or a, 8", PdkOp.OrAM, 8, 0),
            ("xor 9, a", PdkOp.XorMA, 9, 0), ("mov a, 10", PdkOp.MovAM, 10, 0), ("mov 11, a", PdkOp.MovMA, 11, 0),
            ("addc 12", PdkOp.AddcM, 12, 0), ("subc 13", PdkOp.SubcM, 13, 0), ("izsn 14", PdkOp.IzsnM, 14, 0),
            ("dzsn 15", PdkOp.DzsnM, 15, 0), ("inc 16", PdkOp.IncM, 16, 0), ("dec 17", PdkOp.DecM, 17, 0),
            ("clear 18", PdkOp.ClearM, 18, 0), ("xch 19", PdkOp.XchM, 19, 0), ("xch a, 20", PdkOp.XchM, 20, 0),
            ("not 21", PdkOp.NotM, 21, 0), ("neg 22", PdkOp.NegM, 22, 0), ("sr 23", PdkOp.SrM, 23, 0),
            ("sl 24", PdkOp.SlM, 24, 0), ("src 25", PdkOp.SrcM, 25, 0), ("slc 26", PdkOp.SlcM, 26, 0),
            ("ceqsn a, 27", PdkOp.CeqsnAM, 27, 0),
            ("add a, #1", PdkOp.AddAK, 1, 0), ("sub a, #2", PdkOp.SubAK, 2, 0), ("ceqsn a, #3", PdkOp.CeqsnAK, 3, 0),
            ("and a, #4", PdkOp.AndAK, 4, 0), ("or a, #5", PdkOp.OrAK, 5, 0), ("xor a, #6", PdkOp.XorAK, 6, 0),
            ("mov a, #7", PdkOp.MovAK, 7, 0), ("goto 0x3ff", PdkOp.Goto, 0x3ff, 0), ("call 0", PdkOp.Call, 0, 0),
        ];

        var words = Words(number, [.. forms.Select(form => form.Text)]);

        Assert.Equal(forms.Select(form => core.Encode(form.Op, form.Operand, form.Bit)), words);
    }

    [Fact]
    public void The_forms_only_some_cores_have_assemble_there_and_are_refused_elsewhere()
    {
        // the PDK14's and PDK15's own (free-pdk's tables: no cneqsn, no swapc, no comp and no nadd on the PDK13)
        foreach (var number in new[] { 14, 15 })
        {
            var core = Core(number);
            Assert.Equal(
                [core.Encode(PdkOp.CneqsnAK, 9), core.Encode(PdkOp.CneqsnAM, 9), core.Encode(PdkOp.SwapcIo, 0x10, 3),
                    core.Encode(PdkOp.CompAM, 1), core.Encode(PdkOp.NaddMA, 2)],
                Words(number, "cneqsn a, #9", "cneqsn a, 9", "swapc.io 0x10, #3", "comp a, 1", "nadd 2, a"));
        }

        // the PDK15's table reads, nmov and swap m
        var pdk15 = Core(15);
        Assert.Equal([pdk15.Encode(PdkOp.Ldtabl, 0x80), pdk15.Encode(PdkOp.Ldtabh, 0xfe), pdk15.Encode(PdkOp.SwapM, 0xff),
                pdk15.Encode(PdkOp.NmovAM, 1)],
            Words(15, "ldtabl 0x80", "ldtabh 0xfe", "swap 0xff", "nmov a, 1"));

        Assert.Contains("t.s:2: the PDK13 core has no cneqsn a, k", Error("    .area CODE\n    cneqsn a, #1\n", 13), StringComparison.Ordinal);
        Assert.Contains("the PDK13 core has no swapc io.n", Error("    .area CODE\n    swapc.io 0x10, #1\n", 13), StringComparison.Ordinal);
        Assert.Contains("the PDK14 core has no ldtabl m", Error("    .area CODE\n    ldtabl 2\n", 14), StringComparison.Ordinal);
        Assert.Contains("the PDK14 core has no swap m", Error("    .area CODE\n    swap 2\n", 14), StringComparison.Ordinal);
        // xor io, a: in the PDK15's table, but free-pdk marks it not there on the PFS173 (the contract leaves it out)
        Assert.Equal([Core(14).Encode(PdkOp.XorIoA, 0x10)], Words(14, "xor.io 0x10, a"));
        Assert.Contains("the PDK15 core has no xor io, a", Error("    .area CODE\n    xor.io 0x10, a\n", 15), StringComparison.Ordinal);
    }

    [Fact]
    public void Labels_are_word_addresses_in_program_memory_and_byte_addresses_in_RAM()
    {
        var obj = Assemble("""
                .module labels
                .area DATA
            _x::
                .ds 3
            y:
                .ds 1
                .area CODE
            start:
                nop
            next::
                goto next
                mov a, y
                mov a, _x+2
            """);
        var code = obj.Sections.Single(section => section.Area == "CODE");
        var data = obj.Sections.Single(section => section.Area == "DATA");

        Assert.Equal("labels", obj.Module);
        Assert.False(data.IsCode);
        Assert.Equal(4, data.Bytes);
        Assert.True(code.IsCode);
        Assert.Equal(4, code.Words.Count);
        // the file's own labels: relative to their sections, for the linker; the words with their operand 0
        Assert.Equal([PdkOp.Goto, PdkOp.MovAM, PdkOp.MovAM], code.Relocations.Select(relocation => relocation.Op));
        Assert.Equal([(1, "CODE", 1), (2, "DATA", 3), (3, "DATA", 2)],
            code.Relocations.Select(relocation => (relocation.Offset, obj.Sections[relocation.Section].Area, relocation.Addend)));
        Assert.All(code.Relocations, relocation => Assert.Null(relocation.Symbol));
        Assert.Equal(Core(14).Encode(PdkOp.Goto, 0), code.Words[1]);
        // the global ones: x (::) and next (::), at their section's offset
        Assert.Equal([("_x", "DATA", 0), ("next", "CODE", 1)],
            obj.Exports.Select(export => (export.Name, obj.Sections[export.Section].Area, export.Value)));
        Assert.Empty(obj.Imports);
    }

    [Fact]
    public void A_numeric_local_label_is_known_between_two_ordinary_labels_and_across_areas_and_assignments()
    {
        var obj = Assemble("""
                .area CODE
            first:
            1$: nop
                goto 1$
                .area CONST (CODE)
                goto 1$
                .area CODE
                N = 3
                goto 2$
            2$: goto 1$
            second:
            1$: goto 1$
            """);
        var code = obj.Sections.Single(section => section.Area == "CODE");
        var constant = obj.Sections.Single(section => section.Area == "CONST");

        Assert.Equal([(1, 0), (2, 3), (3, 0), (4, 4)], code.Relocations.Select(relocation => (relocation.Offset, relocation.Addend)));
        Assert.Equal(0, constant.Relocations.Single().Addend);
        Assert.Contains("t.s:5: 1$ is not defined: a local label is known between two ordinary labels",
            Error("    .area CODE\n1$: nop\nother:\n    nop\n    goto 1$\n"), StringComparison.Ordinal);
        Assert.Contains("t.s:3: 1$ is defined twice: first at t.s:2", Error("    .area CODE\n1$: nop\n1$: nop\n"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Expressions_bind_as_sdaspdk14s_do()
    {
        // the values sdaspdk14 assembles for each (each line run through it)
        (string Text, int Value)[] cases =
        [
            ("1 | 2 & 0", 1), ("6 ^ 3 & 1", 1), ("6 & 3 ^ 1", 2), ("1 + 2 * 3", 7), ("1 << 2 + 1", 8), ("8 >> 1 + 1", 2),
            ("2 + 1 << 2", 12), ("(1 + 2) * 3", 9), ("~0", 0xff), ("-1", 0xff), ("7 / 2", 3), ("7 % 3", 1), ("(-7 / 2) & 0xff", 0xfc),
            ("(-1) >> 28", 0x0f), ("0x1F", 0x1f), ("0X1f", 0x1f), ("0b101", 5), ("010", 10), ("'A'", 0x41), ("';'", 0x3b),
            ("'a' + 1", 0x62), ("-(2)", 0xfe), ("2-(-1)", 3), ("~1&0xF", 0x0e),
            // < and > take the low and high byte of the value (sdaspdk doubles a plain number's: a fault left out)
            ("<0x1234", 0x34), (">0x1234", 0x12), ("<(0x1234 + 1)", 0x35), ("<0x1234 + 1", 0x35),
        ];

        var words = Words(14, [.. cases.Select(entry => $"mov a, #{entry.Text}")]);

        Assert.Equal(cases.Select(entry => Core(14).Encode(PdkOp.MovAK, entry.Value)), words);
    }

    [Fact]
    public void Assignments_conditionals_and_includes_work_as_the_runtimes_files_use_them()
    {
        var include = """
            ; padauk io for the test
                IO_PA = 0x10
                PDK_CORE = 13
            """;
        var obj = Assemble("""
                .include "io.inc"
                .area CODE
                .if PDK_CORE - 13
                cneqsn a, #0
                .else
                ceqsn a, #0
                .endif
                .ifdef IO_PB
                mov.io a, IO_PB
                .else
                mov.io a, IO_PA
                .endif
                .ifgt 2 - 1
                nop
                .endif
                .ifgt 0 - 1
                reti
                .else
                .if 1
                ret #K
                .endif
                .endif
                K = 2 + 3
            """, 13, name => name == "io.inc" ? include : null);
        var core = Core(13);

        Assert.Equal(
            [core.Encode(PdkOp.CeqsnAK, 0), core.Encode(PdkOp.MovAIo, 0x10), core.Encode(PdkOp.Nop), core.Encode(PdkOp.RetK, 5)],
            obj.Sections.Single().Words);
        Assert.Empty(obj.Exports);
    }

    [Fact]
    public void Ifdef_sees_what_is_defined_above_it()
    {
        var words = Assemble("""
                .area CODE
                .ifdef LATE
                nop
                .else
                reti
                .endif
                LATE = 1
                .ifdef LATE
                ret
                .endif
                .ifndef LATE
                stopsys
                .endif
            """).Sections.Single().Words;

        Assert.Equal([Core(14).Encode(PdkOp.Reti), Core(14).Encode(PdkOp.Ret)], words);
    }

    [Fact]
    public void A_file_gives_its_global_symbols_and_takes_the_others_it_uses_or_declares()
    {
        var obj = Assemble("""
                .module give
                .globl _declared, _here
                .globl _unused_elsewhere
                COUNT == 5
                .area DATA
            _cell:: .ds 2
                .area CODE
            _here:
                call _elsewhere
                mov a, _declared+1
                mov a, #<_table
                mov a, #>(_table + 1)
                ret #COUNT
            """);
        var code = obj.Sections.Single(section => section.Area == "CODE");

        Assert.Equal(["COUNT", "_cell", "_here"], obj.Exports.Select(export => export.Name).Order(StringComparer.Ordinal));
        Assert.Equal(-1, obj.Exports.Single(export => export.Name == "COUNT").Section);
        Assert.Equal(5, obj.Exports.Single(export => export.Name == "COUNT").Value);
        Assert.Equal(["_declared", "_elsewhere", "_table", "_unused_elsewhere"], obj.Imports.Order(StringComparer.Ordinal));
        Assert.Equal(["_elsewhere", "_declared", "_table"], obj.Uses);
        Assert.Equal([("_elsewhere", 0, PdkSelect.None), ("_declared", 1, PdkSelect.None), ("_table", 0, PdkSelect.Low),
                ("_table", 1, PdkSelect.High)],
            code.Relocations.Select(relocation => (relocation.Symbol, relocation.Addend, relocation.Select)));
    }

    [Fact]
    public void Even_aligns_a_RAM_area_and_leaves_program_memory_as_it_is()
    {
        var obj = Assemble("""
                .area DATA
            a1: .ds 3
                .even
            w:: .ds 2
                .area CODE
                nop
                .even
            n:: nop
            """);
        var data = obj.Sections.Single(section => section.Area == "DATA");

        Assert.Equal(6, data.Bytes);
        Assert.Equal(2, data.Alignment);
        Assert.Equal(4, obj.Exports.Single(export => export.Name == "w").Value);
        Assert.Equal(1, obj.Exports.Single(export => export.Name == "n").Value);
    }

    [Theory]
    [InlineData("    movv a, #1", "t.s:2: 'movv' is not an instruction")]
    [InlineData("    t0sn 0x10, #1", "t.s:2: t0sn m.n: RAM address 0x10 is past what it reaches on the PDK13, 0x00-0x0f")]
    [InlineData("    mov a, 0x40", "t.s:2: mov a, m: RAM address 0x40 is past what it reaches on the PDK13, 0x00-0x3f")]
    [InlineData("    mov.io a, 0x32", "t.s:2: mov a, io: I/O address 0x32 is past the PDK13's I/O space, 0x00-0x1f")]
    [InlineData("    goto 0x400", "t.s:2: goto k: word 0x400 is past the 1024 words the PDK13's goto and call reach")]
    [InlineData("    idxm a, 3", "t.s:2: idxm a, m takes an even RAM address (a 16-bit cell), not 0x03")]
    [InlineData("    mov a, #300", "t.s:2: mov a, k: 300 does not fit in a byte (-128 to 255)")]
    [InlineData("    set0 1, #8", "t.s:2: bit 8: a bit is 0 to 7")]
    [InlineData("    mov a, a", "t.s:2: mov takes a, m; m, a; a, #k, not 'a, a'")]
    [InlineData("    mov a, sp", "t.s:2: sp is an I/O register: write mov.io")]
    [InlineData("    mov a, ", "t.s:2: an operand is missing")]
    [InlineData("    mov a, #(5", "t.s:2: a ')' is missing")]
    [InlineData("    mov a, #5+", "t.s:2: a value is missing at the end of the expression")]
    [InlineData("    mov a, #3 > 1", "t.s:2: '>' between two values")]
    [InlineData("    mov a, #0x", "t.s:2: '0x' is not a number")]
    [InlineData("    mov.io a, _far", "t.s:2: mov a, io: an I/O address must be a number known in the file")]
    [InlineData("    mov a, #<_x + 1", "t.s:2: a byte of an address (< or >) takes nothing added after it: write <(x + 1)")]
    [InlineData("    mov a, #_x * 2", "t.s:2: '*' takes numbers, not addresses the linker knows (_x)")]
    [InlineData("    mov a, <_x", "t.s:2: mov a, m: < and > pick a byte of a constant (#<x), not of this operand")]
    [InlineData("    .ds 2", "t.s:2: .ds reserves RAM, in a RAM area (PREG or DATA), not in CODE")]
    [InlineData("    .if LATER\n    .endif\nLATER = 1", "t.s:2: LATER is not defined above: .if needs a value known where it stands")]
    [InlineData("    .else", "t.s:2: .else without an .if")]
    [InlineData("    .endif", "t.s:2: .endif without an .if")]
    [InlineData("    .if 1\n    nop", "t.s:2: this .if has no .endif")]
    [InlineData("    .if 1\n    .else\n    .else\n    .endif", "t.s:4: a second .else in one .if")]
    [InlineData("    .db 1", "t.s:2: .db is not a directive of this assembler")]
    [InlineData("    .include \"missing.inc\"", "t.s:2: the build has no file 'missing.inc' to include")]
    [InlineData("    .area DATA (CODE)", "t.s:2: DATA is RAM, not (CODE)")]
    [InlineData("    .area HOME (ABS)", "t.s:2: .area HOME (ABS): the only option is (CODE)")]
    [InlineData("x:\nx:", "t.s:3: x is defined twice: first at t.s:2")]
    [InlineData("a: nop", "t.s:2: 'a' is the name of a register, not of a symbol")]
    [InlineData("    X = X + 1\n    mov a, #X", "t.s:3: X is defined by itself")]
    [InlineData("    .globl 1$", "t.s:2: 1$ is a local label: it cannot be global")]
    public void A_mistake_names_its_file_and_line(string line, string message)
    {
        var text = "    .area CODE\n" + line + "\n";

        Assert.Contains(message, Error(text, 13), StringComparison.Ordinal);
    }

    [Fact]
    public void An_instruction_in_RAM_and_every_mistake_of_a_file_are_reported_with_an_included_files_own_line()
    {
        var message = Error("""
                .area DATA
                nop
                .area CODE
                .include "bad.inc"
                bogus
            """, 14, name => name == "bad.inc" ? "    X = 1\n    mov a, #999\n" : null);

        Assert.Contains("t.s:2: an instruction in the RAM area DATA", message, StringComparison.Ordinal);
        Assert.Contains("bad.inc:2: mov a, k: 999 does not fit in a byte", message, StringComparison.Ordinal);
        Assert.Contains("t.s:5: 'bogus' is not an instruction", message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_that_includes_itself_stops_with_an_error()
    {
        var message = Error("    .include \"self.inc\"\n", 14, name => name == "self.inc" ? "    .include \"self.inc\"\n" : null);

        Assert.Contains("includes go 16 deep at 'self.inc': does a file include itself?", message, StringComparison.Ordinal);
    }
}
