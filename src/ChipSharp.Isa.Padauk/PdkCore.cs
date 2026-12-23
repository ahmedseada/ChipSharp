using System.Globalization;

namespace ChipSharp.Isa.Padauk;

/// <summary>
/// What a Padauk instruction does, whatever its core's encoding: the same on the PDK13, PDK14 and PDK15 cores (free-pdk's
/// instruction set tables, https://free-pdk.github.io/instruction-sets/PDK13, PDK14 and PDK15). The names are free-pdk's
/// mnemonics: A the accumulator, M a RAM address, IO an I/O address, K a constant, ".n" a bit.
/// </summary>
public enum PdkOp : byte
{
    /// <summary>A code the core does not have.</summary>
    Unknown,
    Nop, Ldsptl, Ldspth, AddcA, SubcA, IzsnA, DzsnA, PcaddA, NotA, NegA, SrA, SlA, SrcA, SlcA, SwapA,
    Wdreset, Pushaf, Popaf, Reset, Stopsys, Stopexe, Engint, Disgint, Ret, Reti,
    XorIoA, MovIoA, MovAIo, RetK, Stt16, Ldt16, IdxmMA, IdxmAM, Ldtabl, Ldtabh, SwapcIo,
    CompAM, CompMA, NaddAM, NaddMA, NmovAM, NmovMA, SwapM,
    AddMA, SubMA, AddcMA, SubcMA, AndMA, OrMA, XorMA, MovMA,
    AddAM, SubAM, AddcAM, SubcAM, AndAM, OrAM, XorAM, MovAM,
    AddcM, SubcM, IzsnM, DzsnM, IncM, DecM, ClearM, XchM, NotM, NegM, SrM, SlM, SrcM, SlcM, CeqsnAM, CneqsnAM,
    T0snIo, T1snIo, Set0Io, Set1Io, T0snM, T1snM, Set0M, Set1M,
    AddAK, SubAK, CeqsnAK, CneqsnAK, AndAK, OrAK, XorAK, MovAK,
    Goto, Call,
}

/// <summary>
/// A decoded instruction: what it does, its operand (an I/O or RAM address, a constant, or a word address of program
/// memory, as its kind has one; 0 else) and the bit of a bit instruction (t0sn, t1sn, set0, set1, swapc).
/// </summary>
public readonly record struct PdkInstruction(PdkOp Op, ushort Operand, byte Bit);

/// <summary>
/// What an instruction's operand is, and so where it is in its word (<see cref="PdkCore.OperandOf"/>): none; an I/O
/// address; a RAM address of a byte instruction; a RAM address of a 16-bit one (ldt16, stt16, idxm, ldtabl, ldtabh), even;
/// an I/O address and a bit; a RAM address and a bit (t0sn, t1sn, set0, set1 m.n); an 8-bit constant; a word address of
/// program memory (goto, call). How far each reaches is the core's (<see cref="PdkCore.OperandLimit"/>).
/// </summary>
public enum PdkOperand : byte
{
    None, Io, Memory, WordMemory, BitIo, BitMemory, Constant, Address,
}

/// <summary>
/// A Padauk core: PDK13 (the PMS150C's), PDK14 (the PFS154's) or PDK15 (the PFS173's). The three share every meaning the
/// simulator needs (the accumulator, FLAG and SP in the I/O space, the stack in RAM growing up, the skip rules, the
/// cycles), and differ in the width of the instruction word (13, 14, 15 bits), so in the width of each field, in where
/// each instruction's code is, and in which instructions are there [FPDK-ISA13, -14, -15: free-pdk's instruction set
/// tables]:
/// <code>
///                         PDK13          PDK14          PDK15
/// goto/call (words)       10 bits (1K)   11 bits (2K)   12 bits (4K)
/// I/O address             5 bits (32)    6 bits (64)    7 bits (128)
/// RAM, byte instructions  6 bits (64 B)  7 bits (128 B) 8 bits (256 B)
/// RAM, bit instructions   4 bits (0-15)  6 bits (0-63)  7 bits (0-127)
/// RAM, 16-bit (ldt16,     5 bits, even   7 bits, even   8 bits, even
///   stt16, idxm)
/// not there               cneqsn, swapc, ldtabl/h, nmov, ldtabl/h, nmov,
///                         comp, nadd,    swap m         -
///                         ldtabl/h, nmov,
///                         swap m
/// </code>
/// mul (PDK13 0x003C, PDK14 and PDK15 0x007C) is in no core here: no chip the simulator has has the multiplier. Each
/// core decodes through a table of every word it can hold (8K, 16K, 32K entries, made the first time the core is used),
/// so a program memory a test changes after the start still decodes as it is. The tables were checked against SDCC
/// 4.6.0's assemblers sdaspdk13, sdaspdk14 and sdaspdk15 (every form, with the smallest and largest operands); nmov,
/// which sdaspdk15 does not assemble, is from free-pdk's PDK15 table alone ("undocumented but working" on the PFS173).
/// </summary>
public sealed class PdkCore
{
    /// <summary>Where an instruction's operand is in its word: <see cref="PdkOperand"/>'s members, in its order.</summary>
    private enum Field : byte
    {
        None, Io, Memory, WordMemory, BitIo, BitMemory, Constant, Address,
    }

    /// <summary>An instruction's code: its word with the operand's bits 0, the operation, and the operand's field.</summary>
    private readonly record struct Form(int Code, PdkOp Op, Field Field);

    // the byte instructions on a RAM address, in their order on every core (PDK13 has no cneqsn a, m: its last one)
    private static readonly PdkOp[] MemoryRun =
    [
        PdkOp.AddMA, PdkOp.SubMA, PdkOp.AddcMA, PdkOp.SubcMA, PdkOp.AndMA, PdkOp.OrMA, PdkOp.XorMA, PdkOp.MovMA,
        PdkOp.AddAM, PdkOp.SubAM, PdkOp.AddcAM, PdkOp.SubcAM, PdkOp.AndAM, PdkOp.OrAM, PdkOp.XorAM, PdkOp.MovAM,
        PdkOp.AddcM, PdkOp.SubcM, PdkOp.IzsnM, PdkOp.DzsnM, PdkOp.IncM, PdkOp.DecM, PdkOp.ClearM, PdkOp.XchM,
        PdkOp.NotM, PdkOp.NegM, PdkOp.SrM, PdkOp.SlM, PdkOp.SrcM, PdkOp.SlcM, PdkOp.CeqsnAM, PdkOp.CneqsnAM,
    ];

    // the instructions on A and a constant, in their order on every core (PDK13 has no cneqsn a, k)
    private static readonly PdkOp[] ConstantRun =
    [
        PdkOp.AddAK, PdkOp.SubAK, PdkOp.CeqsnAK, PdkOp.CneqsnAK, PdkOp.AndAK, PdkOp.OrAK, PdkOp.XorAK, PdkOp.MovAK,
    ];

    private static readonly string[] Mnemonics = MakeMnemonics();

    private readonly Form[] _forms;
    private readonly Lazy<PdkInstruction[]> _table;

    private PdkCore(int number, int ioBits, int memoryBits, int bitMemoryBits, int bitShift, int wordMemoryBits, Form[] forms)
    {
        Number = number;
        IoBits = ioBits;
        MemoryBits = memoryBits;
        BitMemoryBits = bitMemoryBits;
        BitMemoryShift = bitShift;
        WordMemoryBits = wordMemoryBits;
        _forms = forms;
        _table = new Lazy<PdkInstruction[]>(MakeTable);
    }

    /// <summary>
    /// PDK13, the 13-bit core of the PMS150C and PMS15A [FPDK-ISA13; SDCC's sdaspdk13]: the instructions on A at
    /// 0x0010-0x001E and the system's at 0x0030-0x003B; xor io, a 0x0060, mov io, a 0x0080, mov a, io 0x00A0 (io 5 bits);
    /// stt16/ldt16 0x00C0/0x00C1, idxm 0x00E0/0x00E1 (m even, 0x00-0x1E); ret k 0x0100; t0sn/t1sn m.n 0x0200/0x0210 and
    /// set0/set1 m.n 0x0300/0x0310 (n in bits 5-7, m 0x00-0x0F in bits 0-3); the byte instructions on m from 0x0400, 0x40
    /// apart (m 6 bits), ceqsn a, m the last (0x0B80); t0sn, t1sn, set0, set1 io.n 0x0C00-0x0F00 (n in bits 5-7); the
    /// instructions on a constant from 0x1000, 0x100 apart (no cneqsn: 0x1300 is not there); goto 0x1800, call 0x1C00.
    /// </summary>
    public static PdkCore Pdk13 { get; } = new(13, ioBits: 5, memoryBits: 6, bitMemoryBits: 4, bitShift: 5, wordMemoryBits: 5,
    [
        new(0x0000, PdkOp.Nop, Field.None), new(0x0006, PdkOp.Ldsptl, Field.None), new(0x0007, PdkOp.Ldspth, Field.None),
        new(0x0010, PdkOp.AddcA, Field.None), new(0x0011, PdkOp.SubcA, Field.None), new(0x0012, PdkOp.IzsnA, Field.None),
        new(0x0013, PdkOp.DzsnA, Field.None), new(0x0017, PdkOp.PcaddA, Field.None), new(0x0018, PdkOp.NotA, Field.None),
        new(0x0019, PdkOp.NegA, Field.None), new(0x001A, PdkOp.SrA, Field.None), new(0x001B, PdkOp.SlA, Field.None),
        new(0x001C, PdkOp.SrcA, Field.None), new(0x001D, PdkOp.SlcA, Field.None), new(0x001E, PdkOp.SwapA, Field.None),
        new(0x0030, PdkOp.Wdreset, Field.None), new(0x0032, PdkOp.Pushaf, Field.None), new(0x0033, PdkOp.Popaf, Field.None),
        new(0x0035, PdkOp.Reset, Field.None), new(0x0036, PdkOp.Stopsys, Field.None), new(0x0037, PdkOp.Stopexe, Field.None),
        new(0x0038, PdkOp.Engint, Field.None), new(0x0039, PdkOp.Disgint, Field.None), new(0x003A, PdkOp.Ret, Field.None),
        new(0x003B, PdkOp.Reti, Field.None),
        new(0x0060, PdkOp.XorIoA, Field.Io), new(0x0080, PdkOp.MovIoA, Field.Io), new(0x00A0, PdkOp.MovAIo, Field.Io),
        new(0x00C0, PdkOp.Stt16, Field.WordMemory), new(0x00C1, PdkOp.Ldt16, Field.WordMemory),
        new(0x00E0, PdkOp.IdxmMA, Field.WordMemory), new(0x00E1, PdkOp.IdxmAM, Field.WordMemory),
        new(0x0100, PdkOp.RetK, Field.Constant),
        new(0x0200, PdkOp.T0snM, Field.BitMemory), new(0x0210, PdkOp.T1snM, Field.BitMemory),
        new(0x0300, PdkOp.Set0M, Field.BitMemory), new(0x0310, PdkOp.Set1M, Field.BitMemory),
        .. Run(0x0400, 0x40, Field.Memory, MemoryRun[..^1]),
        new(0x0C00, PdkOp.T0snIo, Field.BitIo), new(0x0D00, PdkOp.T1snIo, Field.BitIo),
        new(0x0E00, PdkOp.Set0Io, Field.BitIo), new(0x0F00, PdkOp.Set1Io, Field.BitIo),
        .. Run(0x1000, 0x100, Field.Constant, [.. ConstantRun.Where(op => op != PdkOp.CneqsnAK)], skip: 0x1300),
        new(0x1800, PdkOp.Goto, Field.Address), new(0x1C00, PdkOp.Call, Field.Address),
    ]);

    /// <summary>
    /// PDK14, the 14-bit core of the PFS154, PMS154C, PFS172, PFS122, PMS171B and PMS152 [FPDK-ISA14; SDCC's sdaspdk14]:
    /// the instructions on A at 0x0060-0x006E and the system's at 0x0070-0x007B; xor io, a 0x00C0, mov io, a 0x0180, mov
    /// a, io 0x01C0 (io 6 bits); ret k 0x0200; stt16/ldt16 0x0300/0x0301, idxm 0x0380/0x0381 (m even, 0x00-0x7E); swapc
    /// io.n 0x0400 (n in bits 6-8); comp and nadd 0x0600-0x0780, then the byte instructions on m from 0x0800, 0x80 apart
    /// (m 7 bits); t0sn, t1sn, set0, set1 io.n 0x1800-0x1E00 and m.n 0x2000-0x2600 (m 0x00-0x3F; n in bits 6-8); the
    /// instructions on a constant from 0x2800, 0x100 apart; goto 0x3000, call 0x3800. comp and nadd are optional per chip
    /// (free-pdk: not on the PFS154 and PMS171B); the simulator runs them on every PDK14 chip, as it always has.
    /// </summary>
    public static PdkCore Pdk14 { get; } = new(14, ioBits: 6, memoryBits: 7, bitMemoryBits: 6, bitShift: 6, wordMemoryBits: 7,
    [
        .. SystemForms(),
        new(0x00C0, PdkOp.XorIoA, Field.Io), new(0x0180, PdkOp.MovIoA, Field.Io), new(0x01C0, PdkOp.MovAIo, Field.Io),
        new(0x0200, PdkOp.RetK, Field.Constant),
        new(0x0300, PdkOp.Stt16, Field.WordMemory), new(0x0301, PdkOp.Ldt16, Field.WordMemory),
        new(0x0380, PdkOp.IdxmMA, Field.WordMemory), new(0x0381, PdkOp.IdxmAM, Field.WordMemory),
        new(0x0400, PdkOp.SwapcIo, Field.BitIo),
        .. Run(0x0600, 0x80, Field.Memory, [PdkOp.CompAM, PdkOp.CompMA, PdkOp.NaddAM, PdkOp.NaddMA, .. MemoryRun]),
        new(0x1800, PdkOp.T0snIo, Field.BitIo), new(0x1A00, PdkOp.T1snIo, Field.BitIo),
        new(0x1C00, PdkOp.Set0Io, Field.BitIo), new(0x1E00, PdkOp.Set1Io, Field.BitIo),
        new(0x2000, PdkOp.T0snM, Field.BitMemory), new(0x2200, PdkOp.T1snM, Field.BitMemory),
        new(0x2400, PdkOp.Set0M, Field.BitMemory), new(0x2600, PdkOp.Set1M, Field.BitMemory),
        .. Run(0x2800, 0x100, Field.Constant, ConstantRun),
        new(0x3000, PdkOp.Goto, Field.Address), new(0x3800, PdkOp.Call, Field.Address),
    ]);

    /// <summary>
    /// PDK15, the 15-bit core of the PFS173 [FPDK-ISA15; SDCC's sdaspdk15]: the instructions on A and the system's where
    /// PDK14 has them (0x0060-0x007B); xor io, a 0x0080, mov io, a 0x0100, mov a, io 0x0180 (io 7 bits); ret k 0x0200;
    /// ldtabl/ldtabh 0x0500/0x0501, stt16/ldt16 0x0600/0x0601, idxm 0x0700/0x0701 (m even, 0x00-0xFE); nmov a, m 0x0800,
    /// nmov m, a 0x0900, swap m 0x0A00, comp and nadd 0x0C00-0x0F00, then the byte instructions on m from 0x1000, 0x100
    /// apart (m 8 bits); t0sn, t1sn, set0, set1 io.n 0x3000-0x3C00 and m.n 0x4000-0x4C00 (m 0x00-0x7F; n in bits 7-9);
    /// the instructions on a constant from 0x5000, 0x100 apart; swapc io.n 0x5C00; goto 0x6000, call 0x7000.
    /// </summary>
    public static PdkCore Pdk15 { get; } = new(15, ioBits: 7, memoryBits: 8, bitMemoryBits: 7, bitShift: 7, wordMemoryBits: 8,
    [
        .. SystemForms(),
        new(0x0080, PdkOp.XorIoA, Field.Io), new(0x0100, PdkOp.MovIoA, Field.Io), new(0x0180, PdkOp.MovAIo, Field.Io),
        new(0x0200, PdkOp.RetK, Field.Constant),
        new(0x0500, PdkOp.Ldtabl, Field.WordMemory), new(0x0501, PdkOp.Ldtabh, Field.WordMemory),
        new(0x0600, PdkOp.Stt16, Field.WordMemory), new(0x0601, PdkOp.Ldt16, Field.WordMemory),
        new(0x0700, PdkOp.IdxmMA, Field.WordMemory), new(0x0701, PdkOp.IdxmAM, Field.WordMemory),
        new(0x0800, PdkOp.NmovAM, Field.Memory), new(0x0900, PdkOp.NmovMA, Field.Memory), new(0x0A00, PdkOp.SwapM, Field.Memory),
        .. Run(0x0C00, 0x100, Field.Memory, [PdkOp.CompAM, PdkOp.CompMA, PdkOp.NaddAM, PdkOp.NaddMA, .. MemoryRun]),
        new(0x3000, PdkOp.T0snIo, Field.BitIo), new(0x3400, PdkOp.T1snIo, Field.BitIo),
        new(0x3800, PdkOp.Set0Io, Field.BitIo), new(0x3C00, PdkOp.Set1Io, Field.BitIo),
        new(0x4000, PdkOp.T0snM, Field.BitMemory), new(0x4400, PdkOp.T1snM, Field.BitMemory),
        new(0x4800, PdkOp.Set0M, Field.BitMemory), new(0x4C00, PdkOp.Set1M, Field.BitMemory),
        .. Run(0x5000, 0x100, Field.Constant, ConstantRun),
        new(0x5C00, PdkOp.SwapcIo, Field.BitIo),
        new(0x6000, PdkOp.Goto, Field.Address), new(0x7000, PdkOp.Call, Field.Address),
    ]);

    /// <summary>The three cores, by <see cref="Number"/>.</summary>
    public static IReadOnlyList<PdkCore> All { get; } = [Pdk13, Pdk14, Pdk15];

    /// <summary>The core's number, the bits of its instruction word: 13, 14 or 15 (the target's arch "pdk.core").</summary>
    public int Number { get; }

    /// <summary>"PDK13", "PDK14", "PDK15".</summary>
    public string Name => string.Create(CultureInfo.InvariantCulture, $"PDK{Number}");

    /// <summary>The bits of a word: 0x1FFF, 0x3FFF, 0x7FFF.</summary>
    public int WordMask => (1 << Number) - 1;

    /// <summary>A word of blank program memory (all ones), as easypdkprog reads it: 0x1FFF, 0x3FFF, 0x7FFF.</summary>
    public ushort BlankWord => (ushort)WordMask;

    /// <summary>The words goto and call reach, the PC's: 1024, 2048, 4096 (the target's arch "pdk.programWords").</summary>
    public int ProgramWords => 1 << (Number - 3);

    /// <summary>The I/O addresses an instruction reaches: 32, 64, 128 (the target's arch "pdk.ioSpace").</summary>
    public int IoSpace => 1 << IoBits;

    /// <summary>The RAM addresses a byte instruction reaches: 64, 128, 256 (the target's arch "pdk.ramBytes").</summary>
    public int RamBytes => 1 << MemoryBits;

    /// <summary>The RAM addresses a bit instruction (t0sn, t1sn, set0, set1 m.n) reaches: 16, 64, 128.</summary>
    public int BitMemorySpace => 1 << BitMemoryBits;

    /// <summary>The RAM addresses a 16-bit instruction (ldt16, stt16, idxm; PDK15's ldtabl, ldtabh) reaches, even ones: 32, 128, 256.</summary>
    public int WordMemorySpace => 1 << WordMemoryBits;

    private int IoBits { get; }

    private int MemoryBits { get; }

    private int BitMemoryBits { get; }

    private int BitMemoryShift { get; }

    private int WordMemoryBits { get; }

    /// <summary>The operations the core has, in no order.</summary>
    public IEnumerable<PdkOp> Operations => _forms.Select(form => form.Op);

    /// <summary>What <paramref name="word"/> is on this core; <see cref="PdkOp.Unknown"/> for a code it does not have.</summary>
    public PdkInstruction Decode(int word) => (word & ~WordMask) == 0 ? _table.Value[word] : default;

    /// <summary>Whether the core has <paramref name="op"/>.</summary>
    public bool Has(PdkOp op) => _forms.Any(form => form.Op == op);

    /// <summary>
    /// What <paramref name="op"/>'s operand is on this core (an assembler's and a linker's question: which field a
    /// symbol's value goes into); <see cref="PdkOperand.None"/> for an operation the core does not have.
    /// </summary>
    public PdkOperand OperandOf(PdkOp op) =>
        (PdkOperand)_forms.FirstOrDefault(form => form.Op == op && op != PdkOp.Unknown).Field;

    /// <summary>
    /// The first operand past <paramref name="op"/>'s reach on this core: the I/O space (32, 64, 128), the RAM a byte
    /// instruction reaches (64, 128, 256), a bit instruction (16, 64, 128) or a 16-bit one (32, 128, 256, even addresses
    /// only), 256 for a constant, the words goto and call reach (1024, 2048, 4096); 0 for an operation without an operand.
    /// </summary>
    public int OperandLimit(PdkOp op) => OperandOf(op) switch
    {
        PdkOperand.None => 0,
        PdkOperand.Io or PdkOperand.BitIo => IoSpace,
        PdkOperand.Memory => RamBytes,
        PdkOperand.WordMemory => WordMemorySpace,
        PdkOperand.BitMemory => BitMemorySpace,
        PdkOperand.Constant => 0x100,
        _ => ProgramWords,
    };

    /// <summary>
    /// The word of <paramref name="op"/> with <paramref name="operand"/> (and <paramref name="bit"/>) on this core, e.g. the
    /// factory trim's <c>ret k</c> (PDK13 0x0100 | k, PDK14 and PDK15 0x0200 | k). An operand outside its field, or an
    /// operation the core does not have, throws: no silent truncation, as the assemblers do.
    /// </summary>
    public ushort Encode(PdkOp op, int operand = 0, int bit = 0)
    {
        var form = _forms.FirstOrDefault(form => form.Op == op);
        if (form.Op != op || op == PdkOp.Unknown)
        {
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"The {Name} core has no {Mnemonic(op)}."), nameof(op));
        }

        var (mask, shift) = form.Field switch
        {
            Field.None => (0, 0),
            Field.Io or Field.BitIo => ((1 << IoBits) - 1, IoBits),
            Field.Memory => ((1 << MemoryBits) - 1, 0),
            Field.WordMemory => (((1 << WordMemoryBits) - 1) & ~1, 0),
            Field.BitMemory => ((1 << BitMemoryBits) - 1, BitMemoryShift),
            Field.Constant => (0xFF, 0),
            _ => (ProgramWords - 1, 0),
        };
        var hasBit = form.Field is Field.BitIo or Field.BitMemory;
        if ((operand & ~mask) != 0 || bit is < 0 or > 7 || (!hasBit && bit != 0))
        {
            throw new ArgumentOutOfRangeException(nameof(operand), string.Create(CultureInfo.InvariantCulture,
                $"{Mnemonic(op)} on the {Name} core takes an operand in 0x{mask:x} (and a bit 0-7 for a bit instruction), not 0x{operand:x}, bit {bit}."));
        }

        return (ushort)(form.Code | operand | (hasBit ? bit << shift : 0));
    }

    /// <summary>free-pdk's mnemonic of <paramref name="op"/>, e.g. "xor io, a", "t1sn m.n", "ret k".</summary>
    public static string Mnemonic(PdkOp op) => (int)op < Mnemonics.Length ? Mnemonics[(int)op] : op.ToString();

    public override string ToString() => Name;

    /// <summary>The instructions on A and the system's, at the same codes on PDK14 and PDK15.</summary>
    private static Form[] SystemForms() =>
    [
        new(0x0000, PdkOp.Nop, Field.None), new(0x0006, PdkOp.Ldsptl, Field.None), new(0x0007, PdkOp.Ldspth, Field.None),
        new(0x0060, PdkOp.AddcA, Field.None), new(0x0061, PdkOp.SubcA, Field.None), new(0x0062, PdkOp.IzsnA, Field.None),
        new(0x0063, PdkOp.DzsnA, Field.None), new(0x0067, PdkOp.PcaddA, Field.None), new(0x0068, PdkOp.NotA, Field.None),
        new(0x0069, PdkOp.NegA, Field.None), new(0x006A, PdkOp.SrA, Field.None), new(0x006B, PdkOp.SlA, Field.None),
        new(0x006C, PdkOp.SrcA, Field.None), new(0x006D, PdkOp.SlcA, Field.None), new(0x006E, PdkOp.SwapA, Field.None),
        new(0x0070, PdkOp.Wdreset, Field.None), new(0x0072, PdkOp.Pushaf, Field.None), new(0x0073, PdkOp.Popaf, Field.None),
        new(0x0075, PdkOp.Reset, Field.None), new(0x0076, PdkOp.Stopsys, Field.None), new(0x0077, PdkOp.Stopexe, Field.None),
        new(0x0078, PdkOp.Engint, Field.None), new(0x0079, PdkOp.Disgint, Field.None), new(0x007A, PdkOp.Ret, Field.None),
        new(0x007B, PdkOp.Reti, Field.None),
    ];

    /// <summary>A run of instructions of one field, <paramref name="step"/> apart from <paramref name="start"/>; <paramref name="skip"/> a code left empty.</summary>
    private static IEnumerable<Form> Run(int start, int step, Field field, PdkOp[] ops, int skip = -1)
    {
        var code = start;
        foreach (var op in ops)
        {
            code = code == skip ? code + step : code;
            yield return new Form(code, op, field);
            code += step;
        }
    }

    /// <summary>Every word the core can hold, decoded; two forms that both claim a word are a mistake in the tables.</summary>
    private PdkInstruction[] MakeTable()
    {
        var table = new PdkInstruction[1 << Number];
        var claimed = new PdkOp[table.Length];
        foreach (var form in _forms)
        {
            var mask = FieldMask(form.Field);
            if ((form.Code & mask) != 0 || (form.Code & ~WordMask) != 0)
            {
                throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                    $"{Name}: {Mnemonic(form.Op)}'s code 0x{form.Code:x4} has bits in its operand's field 0x{mask:x4}."));
            }

            // every value of the field: the bits of the mask, counted through
            for (var value = 0; ; value = ((value | ~mask) + 1) & mask)
            {
                var word = form.Code | value;
                if (claimed[word] != PdkOp.Unknown)
                {
                    throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                        $"{Name}: 0x{word:x4} is both {Mnemonic(claimed[word])} and {Mnemonic(form.Op)}."));
                }

                claimed[word] = form.Op;
                table[word] = Operand(form, word);
                if (value == mask)
                {
                    break;
                }
            }
        }

        return table;
    }

    private int FieldMask(Field field) => field switch
    {
        Field.None => 0,
        Field.Io => (1 << IoBits) - 1,
        Field.Memory => (1 << MemoryBits) - 1,
        Field.WordMemory => ((1 << WordMemoryBits) - 1) & ~1,
        Field.BitIo => (7 << IoBits) | ((1 << IoBits) - 1),
        Field.BitMemory => (7 << BitMemoryShift) | ((1 << BitMemoryBits) - 1),
        Field.Constant => 0xFF,
        _ => ProgramWords - 1,
    };

    private PdkInstruction Operand(Form form, int word) => form.Field switch
    {
        Field.None => new(form.Op, 0, 0),
        Field.Io => new(form.Op, (ushort)(word & ((1 << IoBits) - 1)), 0),
        Field.Memory => new(form.Op, (ushort)(word & ((1 << MemoryBits) - 1)), 0),
        Field.WordMemory => new(form.Op, (ushort)(word & ((1 << WordMemoryBits) - 1) & ~1), 0),
        Field.BitIo => new(form.Op, (ushort)(word & ((1 << IoBits) - 1)), (byte)((word >> IoBits) & 7)),
        Field.BitMemory => new(form.Op, (ushort)(word & ((1 << BitMemoryBits) - 1)), (byte)((word >> BitMemoryShift) & 7)),
        Field.Constant => new(form.Op, (ushort)(word & 0xFF), 0),
        _ => new(form.Op, (ushort)(word & (ProgramWords - 1)), 0),
    };

    private static string[] MakeMnemonics()
    {
        var names = new string[Enum.GetValues<PdkOp>().Length];
        void Name(PdkOp op, string text) => names[(int)op] = text;
        Name(PdkOp.Unknown, "an unknown code");
        Name(PdkOp.Nop, "nop");
        Name(PdkOp.Ldsptl, "ldsptl");
        Name(PdkOp.Ldspth, "ldspth");
        Name(PdkOp.AddcA, "addc a");
        Name(PdkOp.SubcA, "subc a");
        Name(PdkOp.IzsnA, "izsn a");
        Name(PdkOp.DzsnA, "dzsn a");
        Name(PdkOp.PcaddA, "pcadd a");
        Name(PdkOp.NotA, "not a");
        Name(PdkOp.NegA, "neg a");
        Name(PdkOp.SrA, "sr a");
        Name(PdkOp.SlA, "sl a");
        Name(PdkOp.SrcA, "src a");
        Name(PdkOp.SlcA, "slc a");
        Name(PdkOp.SwapA, "swap a");
        Name(PdkOp.Wdreset, "wdreset");
        Name(PdkOp.Pushaf, "pushaf");
        Name(PdkOp.Popaf, "popaf");
        Name(PdkOp.Reset, "reset");
        Name(PdkOp.Stopsys, "stopsys");
        Name(PdkOp.Stopexe, "stopexe");
        Name(PdkOp.Engint, "engint");
        Name(PdkOp.Disgint, "disgint");
        Name(PdkOp.Ret, "ret");
        Name(PdkOp.Reti, "reti");
        Name(PdkOp.XorIoA, "xor io, a");
        Name(PdkOp.MovIoA, "mov io, a");
        Name(PdkOp.MovAIo, "mov a, io");
        Name(PdkOp.RetK, "ret k");
        Name(PdkOp.Stt16, "stt16 m");
        Name(PdkOp.Ldt16, "ldt16 m");
        Name(PdkOp.IdxmMA, "idxm m, a");
        Name(PdkOp.IdxmAM, "idxm a, m");
        Name(PdkOp.Ldtabl, "ldtabl m");
        Name(PdkOp.Ldtabh, "ldtabh m");
        Name(PdkOp.SwapcIo, "swapc io.n");
        Name(PdkOp.CompAM, "comp a, m");
        Name(PdkOp.CompMA, "comp m, a");
        Name(PdkOp.NaddAM, "nadd a, m");
        Name(PdkOp.NaddMA, "nadd m, a");
        Name(PdkOp.NmovAM, "nmov a, m");
        Name(PdkOp.NmovMA, "nmov m, a");
        Name(PdkOp.SwapM, "swap m");
        foreach (var (op, i) in MemoryRun.Select((op, i) => (op, i)))
        {
            var name = new[] { "add", "sub", "addc", "subc", "and", "or", "xor", "mov" };
            var rest = new[] { "addc m", "subc m", "izsn m", "dzsn m", "inc m", "dec m", "clear m", "xch m", "not m", "neg m",
                "sr m", "sl m", "src m", "slc m", "ceqsn a, m", "cneqsn a, m" };
            Name(op, i < 8 ? $"{name[i]} m, a" : i < 16 ? $"{name[i - 8]} a, m" : rest[i - 16]);
        }

        Name(PdkOp.T0snIo, "t0sn io.n");
        Name(PdkOp.T1snIo, "t1sn io.n");
        Name(PdkOp.Set0Io, "set0 io.n");
        Name(PdkOp.Set1Io, "set1 io.n");
        Name(PdkOp.T0snM, "t0sn m.n");
        Name(PdkOp.T1snM, "t1sn m.n");
        Name(PdkOp.Set0M, "set0 m.n");
        Name(PdkOp.Set1M, "set1 m.n");
        foreach (var (op, i) in ConstantRun.Select((op, i) => (op, i)))
        {
            Name(op, new[] { "add", "sub", "ceqsn", "cneqsn", "and", "or", "xor", "mov" }[i] + " a, k");
        }

        Name(PdkOp.Goto, "goto k");
        Name(PdkOp.Call, "call k");
        return names;
    }
}
